using UnityEngine; // MonoBehaviour, Camera, Transform, Mathf.
using UnityEngine.UI; // Оверлей визора/HUD.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.23: быстрая вступительная микрокатсцена «Пробуждение» (3.5 с) на старте новой экспедиции.
    /// Камера плавно летит от передних фар стоящего броневика (на фоне падающего вдалеке в океан багрового объекта)
    /// прямо в шлем стоящего рядом персонажа; в конце включается визор/HUD, а по рации (RadioVoiceProcessor) звучит
    /// intro_helios с субтитрами, продолжая играть уже во время свободного геймплея. Ровно через 3.5 с управление
    /// полностью передаётся игроку. В коопе старт и конец синхронизируются хостом через CoopSessionNetwork (серверное время NGO).
    /// </summary>
    [DefaultExecutionOrder(9000)] // Позднее обычных систем, но раньше PlayerBody (10000): камера/тело катсцены перекрывают PlayerRig.
    public class WakeUpCutscene : MonoBehaviour
    {
        public const float Duration = 3.5f; // Длительность микрокатсцены, с.
        public const float EnterHelmetProgress = 0.80f; // С этого момента камера входит в шлем — голова/шлем локального тела скрываются.
        public static bool BlocksGameplay { get; private set; } // Глобальная блокировка управления/камеры игрока на время вступления (и ожидания синхронизации).

        // --- Публичное состояние (для тестов/отладки) ---
        public bool IsPlaying { get; private set; } // Идёт ли сейчас таймлайн микрокатсцены.
        public bool IsFinished { get; private set; } // Микрокатсцена завершена или пропущена.
        public bool HasStarted => _started; // Таймлайн запущен.
        public bool SkippedSilently { get; private set; } // Пропущено без показа (продолжение сейва/таймаут/поздний вход).
        public float Progress { get; private set; } // 0..1 прогресс таймлайна.
        public float Elapsed => Progress * _duration; // Прошедшее время, с.
        public float DurationSeconds => _duration; // Длительность текущего запуска.
        public RadioVoiceProcessor Radio { get; private set; } // Радиотракт с intro_helios и субтитрами (живёт и после катсцены).
        public Camera CutsceneCamera => _player != null ? _player.PlayerCamera : null; // Камера игрока, которой управляет катсцена.
        public Vector3 CameraStartPosition => _p0; // Стартовая точка (у передних фар).
        public Vector3 CameraEndPosition => _p3; // Конечная точка (в шлеме/глазах персонажа).
        public bool MeteorActive => _crimsonActive; // Активен ли падающий багровый объект.
        public Vector3 MeteorPosition => _crimsonRoot != null ? _crimsonRoot.position : Vector3.zero; // Текущая позиция объекта.
        public Vector3 MeteorImpactPosition => _crimsonTo; // Точка падения в океан.
        public float VisorAlpha { get; private set; } // Текущая прозрачность оверлея визора (для тестов).
        public float HudAlpha { get; private set; } // Текущая прозрачность HUD (для тестов).

        WorldBootstrap _world; PlayerRig _player; VanRig _van; PlayerBody _body;
        bool _started, _finished, _waitingSchedule, _waitForHost, _useServerClock; float _waitDeadline;
        double _startClock; float _duration = Duration; float _progress; float _postFade = -1f;
        // Траектория камеры (мировые точки): P0 — у левой передней фары, P1/P2 — обход слева, P3 — глаза персонажа.
        Vector3 _p0, _p1, _p2, _p3, _headPos; Quaternion _endRot; bool _posesReady;
        // Оверлей визора/HUD.
        Canvas _visorCanvas; CanvasGroup _visorGroup; RawImage _visorImage; RawImage _scanImage; Image _flashImage; Text _bootText; Texture2D _visorTex, _scanTex; float _visorAlpha, _hudAlphaCur; bool _overlayBuilt;
        // Падающий багровый объект в океане.
        Transform _crimsonRoot; Light _crimsonLight; ParticleSystem _crimsonTrail; ParticleSystem _crimsonHalo; Vector3 _crimsonFrom, _crimsonTo; float _crimsonDur = 3.0f, _crimsonElapsed; bool _crimsonActive, _crimsonImpacted; float _crimsonAfterImpact, _crimsonAfterImpactStep; Material _crimsonMeshMat, _crimsonCoreMat;
        bool _crimsonBuilt;

        // === Инициализация из WorldBootstrap.Start (новая экспедиция / клиент коопа) ===
        public void Initialize(WorldBootstrap world, bool waitForHostDecision)
        {
            _world = world; _player = world != null ? world.Player : null; _van = world != null ? world.Van : null; _body = _player != null ? _player.Body : null;
            IsFinished = false; _started = false; _finished = false; _waitingSchedule = false; SkippedSilently = false; _postFade = -1f;
            _waitForHost = waitForHostDecision && CoopNetwork.Role == CoopRole.Client && CoopNetwork.IsCoopActive; // Клиент ждёт решения хоста.
            bool coopHost = CoopNetwork.Role == CoopRole.Host && CoopNetwork.IsCoopActive && CoopNetwork.Session != null; // Хост решает сам.
            if (_player == null || _van == null || _body == null) { FinishSkipped(); return; } // Нет мира — нечего показывать.
            PreparePoses(); // Считаем траекторию и конечную позу камеры.
            BuildOverlay(); BuildCrimsonObject(); SetHudAlpha(0f); SetBlocking(true); _waitingSchedule = true; // Готовим визуал и блокируем управление.
            if (coopHost) { _waitDeadline = Time.unscaledTime + 6f; CoopNetwork.Session.HostRequestIntroCutscene(true); Debug.Log("[WakeUpCutscene] Хост запросил синхронное вступление"); }
            else if (_waitForHost) { _waitDeadline = Time.unscaledTime + 7f; Debug.Log("[WakeUpCutscene] Клиент ждёт расписание вступления от хоста"); }
            else BeginTimeline(0f, Duration, false, (double)Time.unscaledTime); // Одиночная игра — стартуем сразу.
        }

        void OnDestroy()
        {
            if (_blockerIsMe) BlocksGameplay = false; // Сцена выгружается — снимаем блокировку.
            if (_visorTex != null) Destroy(_visorTex); if (_scanTex != null) Destroy(_scanTex);
            if (_crimsonRoot != null) Destroy(_crimsonRoot.gameObject);
        }

        static WakeUpCutscene _blocker; bool _blockerIsMe;
        void SetBlocking(bool on)
        {
            if (on) { _blocker = this; _blockerIsMe = true; BlocksGameplay = true; }
            else if (_blockerIsMe || _blocker == null) { _blocker = null; _blockerIsMe = false; BlocksGameplay = false; }
        }

        // === Расчёт траектории: от левой передней фары → обход слева → позади шлема → прямо в глаза ===
        void PreparePoses()
        {
            if (_posesReady) return; _posesReady = true;
            Vector3 up = Vector3.up; Transform vt = _van.transform;
            _p0 = vt.TransformPoint(new Vector3(-2.85f, 1.66f, 8.15f)); // Чуть впереди и левее левой передней фары (в кадре — фары и решётка бронемашины).
            _p1 = vt.TransformPoint(new Vector3(-3.75f, 2.42f, 3.15f)); // Плавный обход переднего левого угла.
            Camera cam = _player.PlayerCamera; // Штатная камера игрока (1-е лицо пешком).
            if (cam != null) { _p3 = cam.transform.position; _endRot = cam.transform.rotation; } // Конечная поза = штатный вид 1-го лица (без скачка после катсцены).
            else { _p3 = _player.transform.position + up * 1.62f; _endRot = Quaternion.LookRotation(_player.transform.forward, up); }
            Vector3 pf = Vector3.ProjectOnPlane(_player.transform.forward, up); if (pf.sqrMagnitude < 0.001f) pf = Vector3.forward; pf.Normalize();
            Vector3 pr = Vector3.Cross(up, pf); // Право в системе персонажа.
            _p2 = _p3 - pf * 1.85f + up * 0.32f - pr * 0.30f; // Позади-слева и чуть выше шлема.
            _headPos = _player.transform.position + up * 1.58f; // Центр шлема.
        }

        void SetHudAlpha(float a)
        {
            HudAlpha = Mathf.Clamp01(a);
            if (_world != null && _world.UI != null) _world.UI.SetHudAlpha(HudAlpha);
        }

        // === Кадровая логика ===
        void Update()
        {
            if (_finished) { UpdatePost(); UpdateCrimsonAfterCutscene(); return; }
            if (!_started && _waitingSchedule) UpdateWaitingForSchedule();
            if (!_started) return;
            double now = _useServerClock && CoopNetwork.Manager != null ? CoopNetwork.Manager.ServerTime.Time : Time.unscaledTimeAsDouble;
            float p = Mathf.Clamp01((float)((now - _startClock) / Mathf.Max(0.05f, _duration)));
            _progress = p; Progress = p;
            _crimsonElapsed = p * _duration; _crimsonAfterImpactStep = Mathf.Min(Time.unscaledDeltaTime, 0.05f); UpdateCrimsonTransform(_crimsonElapsed); // Падение багрового объекта синхронно с таймлайном катсцены (а не по «сырому» первому кадру).
            if (p >= 1f) FinishCutscene(); // Ровно через 3.5 с управление полностью возвращается игроку.
        }

        // Ожидание синхронного расписания хоста (кооп): опрос решения сессии/таймаут.
        void UpdateWaitingForSchedule()
        {
            bool decided = false, play = false; double startServer = 0.0, dur = Duration;
            CoopSessionNetwork session = CoopNetwork.Session;
            if (session != null) { bool known = session.TryGetIntroSchedule(out decided, out play, out startServer, out dur); if (!known) decided = false; }
            if (decided)
            {
                if (!play) { FinishSkipped(); return; } // Хост решил не играть (продолжение сейва).
                double now = CoopNetwork.Manager != null ? CoopNetwork.Manager.ServerTime.Time : startServer;
                double elapsed = now - startServer; float durF = Mathf.Max(0.05f, (float)dur); float progress = Mathf.Clamp01((float)(elapsed / durF));
                if (progress >= 0.995f) { FinishSkipped(); return; } // Вступление уже закончилось, пока грузились.
                BeginTimeline(progress, (float)dur, true, startServer); return;
            }
            if (Time.unscaledTime > _waitDeadline) FinishSkipped(); // Защита от зависания без ответа хоста.
        }

        // Запуск таймлайна (одиночка — сразу; кооп — в общее серверное время).
        void BeginTimeline(float initialProgress, float duration, bool serverClock, double startClock)
        {
            if (_started) return; _started = true; _waitingSchedule = false; IsPlaying = true; _duration = Mathf.Max(0.1f, duration); _useServerClock = serverClock; _startClock = startClock;
            _progress = Mathf.Clamp01(initialProgress); Progress = _progress; _crimsonElapsed = _progress * _duration;
            // Радиотракт с intro_helios: щелчок тангенты + голос через фильтры + шипение + синхронные субтитры.
            Radio = gameObject.AddComponent<RadioVoiceProcessor>(); Radio.SubtitlesEnabled = true;
            Radio.PlayLine(RadioLine.IntroHelios, Mathf.Max(0f, _progress * _duration));
            if (_crimsonBuilt && _crimsonRoot != null) UpdateCrimsonTransform(_crimsonElapsed);
            Debug.Log("[WakeUpCutscene] Старт вступления: progress=" + _progress.ToString("F2") + " duration=" + _duration.ToString("F2") + " serverClock=" + serverClock);
        }

        // Завершение ровно по истечении времени: последний кадр катсцены, HUD/визор включены, управление передано.
        void FinishCutscene()
        {
            if (_finished) return; _finished = true; IsPlaying = false; IsFinished = true; _progress = 1f; Progress = 1f;
            ApplyTimelineVisuals(1f); // Финальная поза камеры = штатная поза 1-го лица игрока (без скачка на следующем кадре).
            SetBlocking(false); // Управление полностью передано игроку.
            SetHudAlpha(1f); _postFade = 0.42f; // Визор плавно растворяется поверх включённого HUD.
            if (_world != null) _world.ShowExpeditionTitle(); // Титр экспедиции — уже в геймплее.
            Debug.Log("[WakeUpCutscene] Вступление завершено (3.5 с) — управление передано игроку. RadioPlaying=" + (Radio != null && Radio.IsVoiceActive));
        }

        // Пропуск без показа (продолжение сейва, таймаут, поздний вход): сразу разблокируем управление и показываем HUD/титр.
        void FinishSkipped()
        {
            if (_finished) return; _finished = true; IsPlaying = false; IsFinished = true; _started = true; SkippedSilently = true; _waitingSchedule = false;
            _progress = 0f; Progress = 0f;
            SetBlocking(false);
            SetHudAlpha(1f);
            if (_world != null) _world.ShowExpeditionTitle();
            if (_crimsonRoot != null) { Destroy(_crimsonRoot.gameObject); _crimsonRoot = null; } _crimsonActive = false;
            if (_visorCanvas != null) _visorCanvas.gameObject.SetActive(false);
            enabled = false; // Компонент больше не нужен.
        }

        // Пост-эффект после катсцены: плавное растворение визора и дожим падающего объекта.
        void UpdatePost()
        {
            if (_postFade > 0f)
            {
                _postFade -= Time.unscaledDeltaTime;
                float a = Mathf.Clamp01(_postFade / 0.42f); VisorAlpha = a;
                if (_visorGroup != null) _visorGroup.alpha = a;
                if (_postFade <= 0f && _visorCanvas != null) _visorCanvas.gameObject.SetActive(false);
            }
            if (!_crimsonActive && _crimsonRoot == null && (_postFade <= 0f)) enabled = false; // Всё завершено — отключаем компонент (радио живёт отдельным компонентом).
        }

        // === Позднее обновление: камера, тело персонажа и оверлей визора (перекрывает обычную камеру, пока PlayerRig заблокирован) ===
        void LateUpdate()
        {
            if (_finished || !_posesReady) return;
            RefreshPositionsFromPlayer(); // Игрок мог доосесть на рельеф в первом кадре — конечная точка всегда совпадает со штатной камерой.
            float t = _started ? _progress : 0f;
            ApplyTimelineVisuals(t);
        }

        // Обновляет конечную позу камеры/шлема по текущему (прижатому к рельефу) корню игрока — без скачка после разблокировки.
        void RefreshPositionsFromPlayer()
        {
            if (_player == null) return; Vector3 up = Vector3.up; Camera cam = _player.PlayerCamera;
            if (cam != null) { _p3 = cam.transform.position; _endRot = cam.transform.rotation; }
            else { _p3 = _player.transform.position + up * 1.62f; _endRot = Quaternion.LookRotation(_player.transform.forward, up); }
            Vector3 pf = Vector3.ProjectOnPlane(_player.transform.forward, up); if (pf.sqrMagnitude < 0.001f) pf = Vector3.forward; pf.Normalize();
            Vector3 pr = Vector3.Cross(up, pf); _p2 = _p3 - pf * 1.85f + up * 0.32f - pr * 0.30f; _headPos = _player.transform.position + up * 1.58f;
        }

        void ApplyTimelineVisuals(float t)
        {
            if (_player == null) return;
            // --- Персонаж: полный скафандр со шлемом в корне; при входе в шлем (t > 0.86) голова скрывается, чтобы камера не видела изнутри ---
            if (_body != null)
            {
                if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true);
                _body.SetFirstPerson(t > EnterHelmetProgress);
                Inventory inv = _player.Inventory;
                _body.SetEquipment(true, inv != null && inv.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), inv != null && inv.HasEquipped((int)EquipmentSlot.Pants, "pants"), inv != null && inv.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), _player.BackpackEquipped);
                _body.transform.position = _player.transform.position; _body.transform.rotation = _player.transform.rotation;
                _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, Time.deltaTime, false, 0f);
            }
            // --- Камера: плавная кривая Безье от фар к глазам + доворот в штатную ориентацию 1-го лица ---
            Camera cam = CutsceneCamera; if (cam == null) return;
            if (!cam.enabled) cam.enabled = true;
            float s = t * t * t * (t * (t * 6f - 15f) + 10f); // Smootherstep: нулевые скорость/ускорение на концах.
            Vector3 pos = Bezier(_p0, _p1, _p2, _p3, s);
            float turn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.66f, 0.93f, t)); // Плавный доворот от взгляда на шлем к взгляду персонажа.
            Vector3 lookHead = _headPos; Vector3 lookFwd = _p3 + _endRot * Vector3.forward * 9f;
            Vector3 look = Vector3.Lerp(lookHead, lookFwd, turn);
            Vector3 dir = look - pos; Quaternion rot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : _endRot;
            float exact = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.90f, 1f, t)); // Последние ~0.35 с — точное совпадение со штатной камерой.
            cam.transform.position = pos; cam.transform.rotation = Quaternion.Slerp(rot, _endRot, exact);
            // --- Визор/HUD: включение в последнюю ~0.9 с с мерцанием, затем штатный HUD ---
            float vp = Mathf.InverseLerp(0.72f, 0.94f, t);
            float flick = Mathf.PerlinNoise(Time.unscaledTime * 46f, 7.1f) > 0.34f ? 1f : 0.32f;
            float visor = vp <= 0f ? 0f : (t >= 0.94f ? 1f : Mathf.Clamp01(vp * 1.15f) * Mathf.Lerp(0.55f, 1f, vp) * Mathf.Lerp(0.5f + 0.5f * flick, 1f, Mathf.Clamp01((t - 0.90f) / 0.04f)));
            VisorAlpha = visor; if (_visorGroup != null) _visorGroup.alpha = visor;
            if (_scanImage != null) _scanImage.uvRect = new Rect(0f, -Time.unscaledTime * 0.45f, 1f, 90f);
            if (_flashImage != null) { float fl = 0.55f * Mathf.Clamp01(1f - Mathf.Abs((t - 0.795f) / 0.045f)) + 0.25f * Mathf.Clamp01(1f - Mathf.Abs((t - 0.76f) / 0.03f)); _flashImage.color = new Color(0.72f, 0.94f, 1f, Mathf.Clamp01(fl) * 0.85f); }
            if (_bootText != null) _bootText.color = new Color(0.45f, 0.9f, 1f, Mathf.Clamp01((vp - 0.45f) * 2.2f) * 0.95f);
            float hp = Mathf.InverseLerp(0.82f, 0.985f, t);
            if (hp <= 0f) { _hudAlphaCur = 0f; SetHudAlpha(0f); }
            else if (hp >= 1f) { _hudAlphaCur = 1f; SetHudAlpha(1f); }
            else { float hf = Mathf.PerlinNoise(Time.unscaledTime * 44f, 3.3f) > 0.30f ? 1f : 0.35f; _hudAlphaCur = Mathf.Clamp01(hp * 1.25f) * Mathf.Lerp(0.25f, 1f, hp) * hf; SetHudAlpha(_hudAlphaCur); }
        }

        static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float u = 1f - t; float uu = u * u, tt = t * t; // Степени.
            return uu * u * a + 3f * uu * t * b + 3f * u * tt * c + tt * t * d; // Кубическая кривая Безье.
        }

        // === Оверлей визора/HUD ===
        void BuildOverlay()
        {
            if (_overlayBuilt) return; _overlayBuilt = true;
            GameObject cgo = new GameObject("WakeUpVisorCanvas", typeof(Canvas), typeof(CanvasScaler));
            cgo.transform.SetParent(transform, false);
            _visorCanvas = cgo.GetComponent<Canvas>(); _visorCanvas.renderMode = RenderMode.ScreenSpaceOverlay; _visorCanvas.sortingOrder = 90; // Под UI (100), поверх мира.
            CanvasScaler sc = cgo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f;
            _visorGroup = cgo.AddComponent<CanvasGroup>(); _visorGroup.alpha = 0f; _visorGroup.blocksRaycasts = false; _visorGroup.interactable = false;
            _visorTex = BuildVisorTexture(512, 288); // Рамка/виньетка шлемного визора (16:9).
            GameObject vgo = new GameObject("VisorFrame", typeof(RectTransform), typeof(RawImage)); vgo.transform.SetParent(cgo.transform, false);
            RectTransform vrt = vgo.GetComponent<RectTransform>(); vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one; vrt.offsetMin = Vector2.zero; vrt.offsetMax = Vector2.zero;
            _visorImage = vgo.GetComponent<RawImage>(); _visorImage.texture = _visorTex; _visorImage.color = Color.white; _visorImage.raycastTarget = false;
            _scanTex = BuildScanlineTexture(); // Лёгкие строки развёртки.
            GameObject sgo = new GameObject("VisorScanlines", typeof(RectTransform), typeof(RawImage)); sgo.transform.SetParent(cgo.transform, false);
            RectTransform srt = sgo.GetComponent<RectTransform>(); srt.anchorMin = Vector2.zero; srt.anchorMax = Vector2.one; srt.offsetMin = Vector2.zero; srt.offsetMax = Vector2.zero;
            _scanImage = sgo.GetComponent<RawImage>(); _scanImage.texture = _scanTex; _scanImage.uvRect = new Rect(0f, 0f, 1f, 90f); _scanImage.color = new Color(0.55f, 0.9f, 1f, 0.10f); _scanImage.raycastTarget = false;
            GameObject fgo = new GameObject("VisorFlash", typeof(RectTransform), typeof(Image)); fgo.transform.SetParent(cgo.transform, false);
            RectTransform frt = fgo.GetComponent<RectTransform>(); frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one; frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
            _flashImage = fgo.GetComponent<Image>(); _flashImage.color = new Color(0.72f, 0.94f, 1f, 0f); _flashImage.raycastTarget = false;
            Font font = RuntimeKit.UiFont();
            _bootText = RuntimeKit.UiText("BootLabel", cgo.transform, "«ГЕЛИОС-7» · ВИЗОР АКТИВЕН", font, 19, new Color(0.45f, 0.9f, 1f, 0f), TextAnchor.LowerLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(64f, 54f), new Vector2(520f, 98f), true);
        }

        // Процедурная текстура визора: тёмная скруглённая виньетка по краям + тонкий голубой контур и мягкое свечение внутри.
        static Texture2D BuildVisorTexture(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false); tex.name = "VisorFrameTex"; tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Bilinear;
            Color[] px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w * 2f - 1f, ny = (y + 0.5f) / h * 2f - 1f; nx *= 1.08f; ny *= 0.95f; // Чуть шире/ниже — форма шлемного стекла.
                    float r = Mathf.Pow(Mathf.Pow(Mathf.Abs(nx), 4.2f) + Mathf.Pow(Mathf.Abs(ny), 4.2f), 1f / 4.2f); // Суперэллипс — скруглённый визор.
                    float dark = Mathf.SmoothStep(0.70f, 1.06f, r); // Затемнение к краям.
                    float rim = Mathf.Exp(-Mathf.Pow((r - 0.865f) / 0.016f, 2f)); // Тонкий контур стекла.
                    float glow = Mathf.SmoothStep(0.62f, 0.86f, r) * (1f - Mathf.SmoothStep(0.86f, 0.96f, r)) * 0.20f; // Мягкое свечение у контура.
                    float scan = 0.5f + 0.5f * Mathf.Sin(y * 1.6f); // Едва заметные строки.
                    Color c = new Color(0.34f, 0.82f, 0.98f, 0f);
                    float a = dark * 0.90f + glow * 0.55f; // Тёмно-синяя вуаль по краям.
                    float alpha = Mathf.Clamp01(a + rim * 0.62f);
                    float rr = Mathf.Lerp(0.015f, 0.36f, dark) + 0.22f * glow + 0.50f * rim; // Центр — почти прозрачный тёмный, края — синевато-чёрные.
                    float gg = Mathf.Lerp(0.035f, 0.82f, rim) + 0.10f * scan * dark; float bb = Mathf.Lerp(0.075f, 0.98f, rim) + 0.12f * scan * dark;
                    px[y * w + x] = new Color(Mathf.Clamp01(rr + 0.05f * scan * dark), Mathf.Clamp01(gg), Mathf.Clamp01(bb), alpha * (0.94f + 0.06f * scan));
                }
            tex.SetPixels(px); tex.Apply(false, false); return tex;
        }

        // Таловая текстура развёртки (2×8): светлая строка/тёмный промежуток, тайлится по вертикали.
        static Texture2D BuildScanlineTexture()
        {
            Texture2D tex = new Texture2D(2, 8, TextureFormat.RGBA32, false); tex.name = "VisorScanTex"; tex.wrapMode = TextureWrapMode.Repeat; tex.filterMode = FilterMode.Point;
            Color[] px = new Color[16]; for (int y = 0; y < 8; y++) { float a = y == 0 || y == 1 ? 1f : 0.12f; for (int x = 0; x < 2; x++) px[y * 2 + x] = new Color(1f, 1f, 1f, a); }
            tex.SetPixels(px); tex.Apply(false, false); return tex;
        }

        // === Падающий багровый объект в океане (фон вступительной сцены) ===
        void BuildCrimsonObject()
        {
            if (_crimsonBuilt) return; _crimsonBuilt = true;
            // Направление взгляда от старта камеры на персонажа; объект падает вдалеке справа от шлема, в сторону океана (юг).
            Vector3 flat = _headPos - _p0; flat.y = 0f; if (flat.sqrMagnitude < 0.001f) flat = Vector3.back; flat.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, flat).normalized; // Экранное «вправо» стартового кадра.
            Vector3 impactDir = (flat + right * 0.20f).normalized;
            _crimsonTo = new Vector3(_p0.x, 0f, _p0.z) + impactDir * 1350f; _crimsonTo.y = OceanWater.WaterLevel + 0.5f; // Точка падения — далёкая гладь океана.
            _crimsonFrom = _crimsonTo - impactDir * 170f + Vector3.up * 540f; // Старт высоко в небе над океаном.
            GameObject root = new GameObject("CrimsonFallingObject"); root.transform.SetParent(transform, false); root.transform.position = _crimsonFrom; _crimsonRoot = root.transform;
            if (_crimsonMeshMat == null) _crimsonMeshMat = RuntimeKit.Lit("CrimsonBolideCrust", new Color(0.22f, 0.035f, 0.015f), 0f, 0.25f, new Color(4.6f, 0.48f, 0.08f)); // Тёмная кора с багровым свечением.
            if (_crimsonCoreMat == null) _crimsonCoreMat = RuntimeKit.Lit("CrimsonBolideCore", new Color(0.60f, 0.16f, 0.04f), 0f, 0.2f, new Color(8.5f, 1.9f, 0.35f)); // Раскалённое ядро.
            // Вытянутое тело-капля вдоль вектора падения (+Z локально — вниз к океану).
            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere); Collider cc = core.GetComponent<Collider>(); if (cc != null) Destroy(cc);
            core.name = "BolideCore"; core.transform.SetParent(root.transform, false); core.transform.localPosition = new Vector3(0f, 0f, 18f); core.transform.localScale = new Vector3(54f, 54f, 122f);
            MeshRenderer cmr = core.GetComponent<MeshRenderer>(); cmr.sharedMaterial = _crimsonCoreMat; cmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; cmr.receiveShadows = false;
            GameObject tail = GameObject.CreatePrimitive(PrimitiveType.Sphere); Collider tc = tail.GetComponent<Collider>(); if (tc != null) Destroy(tc);
            tail.name = "BolideTail"; tail.transform.SetParent(root.transform, false); tail.transform.localPosition = new Vector3(0f, 0f, -82f); tail.transform.localScale = new Vector3(68f, 68f, 196f);
            MeshRenderer tmr = tail.GetComponent<MeshRenderer>(); tmr.sharedMaterial = _crimsonMeshMat; tmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; tmr.receiveShadows = false;
            // Багровый свет — даёт тёплый отсвет и усиливает ощущение далёкого падения.
            GameObject lgo = new GameObject("BolideLight"); lgo.transform.SetParent(root.transform, false); _crimsonLight = lgo.AddComponent<Light>(); _crimsonLight.type = LightType.Point; _crimsonLight.color = new Color(1f, 0.24f, 0.07f, 1f); _crimsonLight.intensity = 10f; _crimsonLight.range = 1300f; _crimsonLight.shadows = LightShadows.None;
            // Мягкое ореольное свечение (один крупный билборд-«спрайт» частицы, локальное пространство — летит вместе с объектом).
            _crimsonHalo = BuildHaloParticle(root.transform);
            // Огненный шлейф (частицы в мировом пространстве остаются позади и вытягиваются в след).
            _crimsonTrail = BuildTrailParticle(root.transform);
            _crimsonActive = true; _crimsonImpacted = false; _crimsonAfterImpact = 0f;
            UpdateCrimsonTransform(0f);
        }

        static ParticleSystem BuildHaloParticle(Transform parent)
        {
            GameObject go = new GameObject("BolideHalo"); go.transform.SetParent(parent, false);
            ParticleSystem ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main; main.loop = false; main.playOnAwake = false; main.duration = 5f; main.startLifetime = 9999f; main.startSpeed = 0f; main.startSize = 460f; main.startColor = new Color(1.9f, 0.36f, 0.09f, 0.55f); main.simulationSpace = ParticleSystemSimulationSpace.Local; main.maxParticles = 2; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = false; ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = false;
            ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>(); pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = RuntimeKit.SoftSparkMaterial("CrimsonBolideHaloMat"); pr.maxParticleSize = 500f; pr.sortingFudge = -10f; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
            ps.Play(false); ps.Emit(1); // Один постоянный мягкий ореол.
            return ps;
        }

        static ParticleSystem BuildTrailParticle(Transform parent)
        {
            GameObject go = new GameObject("BolideTrail"); go.transform.SetParent(parent, false); go.transform.localPosition = new Vector3(0f, 0f, -70f);
            ParticleSystem ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main; main.loop = true; main.playOnAwake = true; main.prewarm = true; main.duration = 4f; main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f); main.startSpeed = new ParticleSystem.MinMaxCurve(8f, 30f); main.startSize = new ParticleSystem.MinMaxCurve(34f, 72f); main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.18f, 0.9f)); main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f); main.gravityModifier = 0f; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 240; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = 135f;
            ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 9f; sh.radius = 16f; sh.length = 26f; sh.rotation = new Vector3(0f, 180f, 0f); // Назад, против движения.
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime; col.enabled = true;
            Gradient g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.42f, 0.12f), 0.35f), new GradientColorKey(new Color(0.55f, 0.09f, 0.03f), 0.72f), new GradientColorKey(new Color(0.12f, 0.04f, 0.04f), 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.62f, 0.35f), new GradientAlphaKey(0.28f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.85f), new Keyframe(0.5f, 1.25f), new Keyframe(1f, 1.8f)));
            ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>(); pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = RuntimeKit.SoftSparkMaterial("CrimsonBolideTrailMat"); pr.maxParticleSize = 400f; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
            ps.Play(false); return ps;
        }

        // После завершения катсцены дожим падения/затухания идёт по реальному времени с ограничением шага (защита от огромного первого кадра).
        void UpdateCrimsonAfterCutscene()
        {
            if (!_crimsonActive || _crimsonRoot == null) return;
            if (!_crimsonImpacted) _crimsonElapsed = Mathf.Max(_crimsonElapsed, _duration); // После катсцены объект уже у океана/упал.
            _crimsonAfterImpactStep = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            UpdateCrimsonTransform(_crimsonElapsed);
        }

        void UpdateCrimsonTransform(float elapsed)
        {
            if (_crimsonRoot == null) return;
            float u = Mathf.Clamp01(elapsed / _crimsonDur); float k = Mathf.Pow(u, 1.55f); // Ускорение свободного падения.
            Vector3 pos = Vector3.Lerp(_crimsonFrom, _crimsonTo, k);
            Vector3 vel = (_crimsonTo - _crimsonFrom).normalized; // Вектор движения (в океан, вниз).
            _crimsonRoot.position = pos; _crimsonRoot.rotation = Quaternion.LookRotation(vel, Vector3.up);
            if (_crimsonLight != null) _crimsonLight.intensity = Mathf.Lerp(11f, 8f, u);
            if (u >= 1f && !_crimsonImpacted) // Падение в океан: вспышка и затухание шлейфа.
            {
                _crimsonImpacted = true; _crimsonAfterImpact = 0f;
                if (_crimsonTrail != null) { ParticleSystem.EmissionModule em = _crimsonTrail.emission; em.enabled = false; }
                if (_crimsonHalo != null) { ParticleSystem.EmissionModule em = _crimsonHalo.emission; em.enabled = false; _crimsonHalo.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
                if (_crimsonLight != null) { _crimsonLight.intensity = 34f; _crimsonLight.range = 1800f; }
                Transform coreT = _crimsonRoot.Find("BolideCore"); if (coreT != null) coreT.gameObject.SetActive(false);
                Transform tailT = _crimsonRoot.Find("BolideTail"); if (tailT != null) tailT.gameObject.SetActive(false);
                Debug.Log("[WakeUpCutscene] Багровый объект упал в океан: " + _crimsonTo.ToString("F0"));
            }
            if (_crimsonImpacted)
            {
                _crimsonAfterImpact += (_crimsonAfterImpactStep > 0f ? _crimsonAfterImpactStep : 0f); // Шаг передаёт Update/UpdateCrimsonAfterCutscene.
                if (_crimsonLight != null) _crimsonLight.intensity = Mathf.Lerp(26f, 0f, Mathf.Clamp01(_crimsonAfterImpact / 0.8f));
                if (_crimsonAfterImpact >= 2.6f) { Destroy(_crimsonRoot.gameObject); _crimsonRoot = null; _crimsonActive = false; } // Шлейф догорел — убираем объект.
            }
        }
    }
}
