using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LunarVan
{
    /// <summary>Вклад одного игрока в научную квоту для итогового окна.</summary>
    [Serializable]
    public class FinalePlayerStat
    {
        public string name; // Позывной/ник игрока.
        public int crystals; // Сколько кристаллов собрал игрок.
        public int samples; // Сколько проб грунта/ресурсов собрал игрок.
        public bool host; // Хост ли это.
    }

    /// <summary>Итоговая статистика экспедиции для окна «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА» (передаётся по сети как JSON).</summary>
    [Serializable]
    public class FinaleSummaryData
    {
        public string planetTitle; // Название завершённой экспедиции/планеты.
        public float elapsedSeconds; // Время в пути, с.
        public int stormsSurvived; // Пережитые бури.
        public int totalCrystals; // Собрано кристаллов (команда).
        public int totalSamples; // Собрано проб грунта/ресурсов (команда).
        public int quotaCrystals; // Квота по кристаллам.
        public int quotaSamples; // Квота по пробам.
        public FinalePlayerStat[] players; // Вклад игроков.
    }

    /// <summary>
    /// v1.25: финальная постановочная катсцена экспедиции на вершине Горы (SummitFinaleCutscene).
    /// Запускается при активации терминала маяка-резонатора с выполненной научной квотой: камера плавно облетает броневик и
    /// персонажа (в актуальных цветах скафандра) на фоне панорамы острова внизу; огромная антенна-резонатор раскладывается и
    /// бьёт лучом кристаллов вверх, прожигая магнитный купол в небе; одновременно идёт outro_helios через RadioVoiceProcessor
    /// с синхронными субтитрами. Сразу после завершения аудио открывается итоговое окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА» со статистикой
    /// и кнопкой возврата в Главное меню. В коопе старт, купол, аудио и итоги синхронизируются хостом (NGO ServerTime + JSON).
    /// </summary>
    [DefaultExecutionOrder(9500)]
    public class SummitFinaleCutscene : MonoBehaviour
    {
        public const float DomeRadius = 340f; // Радиус энергетического купола над вершиной (м).
        public const float DomeHitProgress = 0.135f; // Прогресс катсцены, когда луч прожигает купол (~7.6 с из 56.5 с).
        public const float BeamIgniteProgress = 0.108f; // Зажигание луча после раскрытия антенны (~6.1 с).
        public const float FoldStartProgress = 0.02f, FoldEndProgress = 0.104f; // Раскрытие антенны (~1.1–5.9 с).
        public const float SummaryPublishProgress = 0.985f; // Хост рассылает итоги чуть заранее, чтобы клиенты получили их к открытию окна.
        public static bool BlocksGameplay { get; private set; } // Блокировка управления на время катсцены и итогового окна.
        public static SummitFinaleCutscene Instance { get; private set; } // Активный экземпляр (для UI/сети/тестов).

        // --- Публичное состояние (для тестов/отладки) ---
        public bool IsScheduled => _scheduled; // Катсцена запланирована.
        public bool HasStarted => _started; // Таймлайн запущен.
        public bool IsFinished => _finished; // Катсцена завершена (открыто окно итогов).
        public bool IsPlaying => _started && !_finished; // Идёт ли показ.
        public float Progress { get; private set; } // 0..1 прогресс катсцены (синхронно по серверному времени).
        public float Elapsed => _elapsed; // Секунд от начала.
        public float DurationSeconds => _duration; // Полная длительность (длина outro_helios + хвост щелчка).
        public RadioVoiceProcessor Radio => _radio; // Радиотракт с outro_helios и субтитрами.
        public ResonatorAntenna Antenna => _world != null ? _world.Resonator : null; // Антенна-резонатор на вершине.
        public bool DomeActive => _domeRoot != null && _domeRoot.gameObject.activeSelf; // Виден ли ещё магнитный купол.
        public bool DomePierced { get; private set; } // Прожжён ли купол лучом.
        public bool BeamFiring { get; private set; } // Активен ли луч кристаллов.
        public float CameraOrbitAngle { get; private set; } // Текущий угол облёта (для тестов).
        public bool SummaryOpen { get; private set; } // Открыто ли окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
        public bool SummaryFromHost { get; private set; } // Пришли ли итоги по сети от хоста.
        public FinaleSummaryData CurrentSummary { get; private set; } // Текущие данные итогов.
        public string SummaryTitleText => _summaryTitle != null ? _summaryTitle.text : ""; // Заголовок окна.
        public string SummarySubtitleText => _summarySubtitle != null ? _summarySubtitle.text : ""; // Подзаголовок окна.
        public string SummaryStatsText => _summaryStats != null ? _summaryStats.text : ""; // Статистика забега.
        public string SummaryPlayersText => _summaryPlayers != null ? _summaryPlayers.text : ""; // Вклад игроков.
        public string SummaryButtonLabel => _summaryButtonLabel != null ? _summaryButtonLabel.text : ""; // Надпись на кнопке.
        public bool SummaryHasMenuButton => _summaryButton != null; // Есть ли кнопка возврата в меню.
        public Camera CutsceneCamera => _player != null ? _player.PlayerCamera : null; // Камера игрока, которой управляет катсцена.
        public Vector3 DomeApexWorld => _domeCenter + Vector3.up * DomeRadius; // Верхняя точка купола (туда бьёт луч).

        WorldBootstrap _world; PlayerRig _player; VanRig _van; PlayerBody _body;
        bool _scheduled, _started, _finished, _useServerClock; double _startServer; float _duration = 56.5f; float _progress, _elapsed; float _waitDeadline;
        bool _summaryPublished; bool _summaryBuilt; bool _summaryFallbackLogged; double _lastClockNow; float _antennaBeamNow;
        RadioVoiceProcessor _radio; float _origFov = 60f; Vector3 _domeCenter;

        // --- Магнитный купол ---
        Transform _domeRoot; MeshRenderer _domeShell, _domeRibbons; Material _domeShellMat, _domeRibbonMat; Transform _domeFlash; MeshRenderer _domeFlashR; Material _domeFlashMat; Transform _domeRing; MeshRenderer _domeRingR; Material _domeRingMat; Light _domeFlashLight; ParticleSystem _domeSparks; bool _domeSparksEmitted; float _domeAlpha = 1f; float _domeHitLocal = -1f;

        // --- Итоговое окно ---
        Canvas _summaryCanvas; Text _summaryTitle, _summarySubtitle, _summaryStats, _summaryPlayers, _summaryButtonLabel; Button _summaryButton; RectTransform _summaryPanel; float _summaryShownAt; bool _summaryUiBound;

        // --- Ключевые кадры камеры (облёт вокруг броневика и персонажа) ---
        struct CamKey { public float p, yaw, radius, height, antW, domeW, upOff, fov; }
        static readonly CamKey[] Keys =
        {
            new CamKey { p = 0.000f, yaw = 205f, radius = 24f, height = 12.0f, antW = 0.12f, domeW = 0.00f, upOff = -1.0f, fov = 56f },
            new CamKey { p = 0.038f, yaw = 240f, radius = 22f, height = 8.5f, antW = 0.20f, domeW = 0.00f, upOff = 1.0f, fov = 56f },
            new CamKey { p = 0.078f, yaw = 275f, radius = 20f, height = 4.0f, antW = 0.40f, domeW = 0.00f, upOff = 4.0f, fov = 58f },
            new CamKey { p = 0.106f, yaw = 291f, radius = 25f, height = 3.0f, antW = 0.42f, domeW = 0.05f, upOff = 5.0f, fov = 64f },
            new CamKey { p = 0.125f, yaw = 303f, radius = 27f, height = 2.5f, antW = 0.38f, domeW = 0.10f, upOff = 0.0f, fov = 68f },
            new CamKey { p = 0.150f, yaw = 312f, radius = 28f, height = 2.8f, antW = 0.34f, domeW = 0.12f, upOff = 0.0f, fov = 70f },
            new CamKey { p = 0.185f, yaw = 330f, radius = 28f, height = 3.0f, antW = 0.30f, domeW = 0.12f, upOff = 0.0f, fov = 68f },
            new CamKey { p = 0.250f, yaw = 360f, radius = 27f, height = 7.0f, antW = 0.20f, domeW = 0.05f, upOff = 3.0f, fov = 60f },
            new CamKey { p = 0.360f, yaw = 410f, radius = 26f, height = 14.0f, antW = 0.05f, domeW = 0.00f, upOff = -1.5f, fov = 55f },
            new CamKey { p = 0.520f, yaw = 490f, radius = 28f, height = 17.0f, antW = 0.00f, domeW = 0.00f, upOff = -2.5f, fov = 52f },
            new CamKey { p = 0.720f, yaw = 575f, radius = 26f, height = 13.0f, antW = 0.00f, domeW = 0.00f, upOff = -1.0f, fov = 52f },
            new CamKey { p = 0.880f, yaw = 640f, radius = 22f, height = 8.0f, antW = 0.05f, domeW = 0.00f, upOff = 1.5f, fov = 53f },
            new CamKey { p = 1.000f, yaw = 690f, radius = 19f, height = 6.0f, antW = 0.08f, domeW = 0.00f, upOff = 2.5f, fov = 53f }
        };

        // === Создание/планирование ===
        public static SummitFinaleCutscene Ensure(WorldBootstrap world)
        {
            if (Instance != null && Instance._world == world && Instance.gameObject != null && Instance.gameObject.activeInHierarchy) return Instance; // Уже есть.
            GameObject go = new GameObject("SummitFinaleCutscene"); go.transform.SetParent(world.transform, false); // Дочерний миру.
            SummitFinaleCutscene c = go.AddComponent<SummitFinaleCutscene>(); Instance = c; c._world = world; // Инициализация ссылок.
            c._player = world.Player; c._van = world.Van; c._body = c._player != null ? c._player.Body : null;
            if (c._player != null && c._player.PlayerCamera != null) c._origFov = c._player.PlayerCamera.fieldOfView; // Запоминаем штатный FOV.
            return c; // Готово.
        }

        // Планирует старт катсцены в общее (или локальное) время. Для кооп-клиентов/хоста startServer — серверное время NGO.
        public void ScheduleStart(double startServer, float duration, bool serverClock)
        {
            _scheduled = true; _started = false; _finished = false; _summaryPublished = false; _progress = 0f; _elapsed = 0f;
            _startServer = startServer; _duration = Mathf.Max(5f, duration); _useServerClock = serverClock; _waitDeadline = Time.unscaledTime + 12f;
            SetBlocking(true); if (_world != null && _world.UI != null) _world.UI.SetHudAlpha(0f); // Прячем HUD на время показа.
            if (_player != null && _player.PlayerCamera != null) _origFov = _player.PlayerCamera.fieldOfView;
            Debug.Log("[SummitFinale] Запланирован старт: duration=" + _duration.ToString("F2") + " serverClock=" + serverClock + " startServer=" + startServer.ToString("F2"));
        }

        void SetBlocking(bool on)
        {
            if (on) { Instance = this; BlocksGameplay = true; }
            else if (Instance == this) { BlocksGameplay = false; }
        }

        void OnDestroy()
        {
            if (Instance == this) { Instance = null; BlocksGameplay = false; } // Сцена выгружается (выход в меню) — снимаем блокировку.
            if (_summaryCanvas != null) Destroy(_summaryCanvas.gameObject); // Чистим UI.
            if (_domeRoot != null) Destroy(_domeRoot.gameObject); // Купол.
        }

        // === Кадровая логика ===
        void Update()
        {
            if (!_scheduled) return;
            double now = _useServerClock && CoopNetwork.Manager != null ? CoopNetwork.Manager.ServerTime.Time : Time.unscaledTimeAsDouble;
            _lastClockNow = now;
            if (!_started)
            {
                double elapsed = now - _startServer;
                if (elapsed < 0.0) { if (Time.unscaledTime > _waitDeadline) _startServer = now; return; } // Ждём общего времени старта.
                if (elapsed >= _duration - 0.05) elapsed = 0.0; // Защита от зависшего времени.
                BeginTimeline(Mathf.Clamp01((float)(elapsed / Mathf.Max(0.1f, (float)_duration))));
            }
            if (!_started) return;
            _elapsed = (float)(now - _startServer); _progress = Mathf.Clamp01(_elapsed / Mathf.Max(0.1f, _duration)); Progress = _progress;
            if (!_finished)
            {
                if (CoopNetwork.IsHost && CoopNetwork.Session != null && !_summaryPublished && _progress >= SummaryPublishProgress) PublishHostSummary(); // Хост рассылает итоги чуть заранее.
                if (_progress >= 1f) FinishCutscene(); // Аудио доиграло — сразу открываем окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
            }
            if (SummaryOpen) UpdateSummaryState();
        }

        void LateUpdate()
        {
            if (!_started) return;
            if (!_finished) ApplyAt(_progress); // Камера/тело/антенна/купол — в LateUpdate, перекрывая штатную камеру (PlayerRig заблокирован).
        }

        // Запуск таймлайна в общем времени; аудио outro_helios стартует синхронно с катсценой.
        void BeginTimeline(float initialProgress)
        {
            if (_started) return; _started = true; _finished = false; _progress = Mathf.Clamp01(initialProgress); Progress = _progress;
            if (_world != null && _world.InterceptRadio != null && _world.InterceptRadio.IsVoiceActive) _world.InterceptRadio.Stop(); // Перехват с серпантина не должен накладываться.
            _radio = gameObject.AddComponent<RadioVoiceProcessor>(); _radio.SubtitlesEnabled = true; // Тот же DSP-тракт рации + синхронные субтитры «Гелиоса».
            _radio.PlayLine(RadioLine.OutroHelios, Mathf.Max(0f, _progress * _duration)); // Финальная реплика «Возвращаемся домой!».
            if (_world != null && _world.UI != null) _world.UI.SetHudAlpha(0f);
            BuildDome(); // Строим магнитный купол над вершиной (появляется в небе на весь показ).
            if (!_summaryUiBound) BuildSummaryUI();
            if (CoopNetwork.Role == CoopRole.Client && CoopNetwork.Session != null && _world != null) // Клиент сразу сообщает хосту свой вклад в квоту.
                CoopNetwork.Session.SubmitRunStatsServerRpc(_world.LocalPlayerName, Mathf.Max(_world.RunCollectedCrystals, _world.QuotaCrystalCount), Mathf.Max(_world.RunCollectedSamples, _world.QuotaSampleCount));
            Debug.Log("[SummitFinale] Старт финальной катсцены: progress=" + _progress.ToString("F3") + " duration=" + _duration.ToString("F2") + " radioActive=" + _radio.IsVoiceActive);
            ApplyAt(_progress);
        }

        // v1.26: досрочное завершение финальной катсцены по G (outro_helios прерывается, сразу открывается окно итогов).
        public void SkipToSummary()
        {
            if (!_started || _finished) return; // Уже завершено/не запущено.
            Debug.Log("[SummitFinale] Досрочное завершение катсцены по G (progress=" + _progress.ToString("F2") + ") — открываем окно итогов.");
            FinishCutscene();
        }

        // Хост: публикует итоги (JSON) клиентам заранее, чтобы к концу аудио они уже были у всех.
        void PublishHostSummary()
        {
            _summaryPublished = true;
            if (_world == null) return;
            FinaleSummaryData data = _world.BuildFinaleSummaryHost(); if (data == null) return;
            if (CoopNetwork.IsCoopActive && CoopNetwork.Session != null) CoopNetwork.Session.HostBroadcastFinaleSummary(data); // JSON всем клиентам.
        }

        // Завершение катсцены (аудио доиграло): открываем итоговое окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА».
        void FinishCutscene()
        {
            if (_finished) return; _finished = true; _progress = 1f; Progress = 1f; _elapsed = _duration;
            ApplyAt(1f); // Финальная точка камеры — красивый кадр на фоне окна итогов.
            // Итоги: хост/одиночка строят полные данные; клиент берёт JSON от хоста (или локальный резерв, если ещё не пришёл).
            FinaleSummaryData data = null; bool fromHost = false;
            if (CoopNetwork.Role == CoopRole.Client && CoopNetwork.IsCoopActive && CoopNetwork.Session != null)
            {
                string json = CoopNetwork.Session.FinaleSummaryJson; // Итоги, разосланные хостом.
                if (!string.IsNullOrEmpty(json)) { try { data = JsonUtility.FromJson<FinaleSummaryData>(json); fromHost = data != null; } catch (Exception) { data = null; } }
                if (data == null && _world != null) data = _world.BuildFinaleSummaryLocal(); // Резерв до прихода сетевого пакета.
            }
            else if (_world != null) { data = _world.BuildFinaleSummaryHost(); fromHost = false; if (CoopNetwork.IsHost && CoopNetwork.Session != null) { CoopNetwork.Session.HostBroadcastFinaleSummary(data); _summaryPublished = true; } } // v1.25/v1.26: финальные итоги всегда рассылаются хостом (в т.ч. при досрочном пропуске по G).
            if (data == null) data = new FinaleSummaryData { planetTitle = "ЛУННАЯ БАЗА", quotaCrystals = 10, quotaSamples = 5, players = new FinalePlayerStat[0] };
            OpenSummary(data, fromHost);
            Debug.Log("[SummitFinale] Катсцена завершена (audio ended=" + (_radio == null || !_radio.IsVoiceActive) + ") — открыто окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА»; crystals=" + data.totalCrystals + " samples=" + data.totalSamples + " storms=" + data.stormsSurvived + " time=" + data.elapsedSeconds.ToString("F1") + " players=" + (data.players != null ? data.players.Length : 0) + " fromHost=" + fromHost);
        }

        // Сетевые итоги от хоста (вызывается из CoopSessionNetwork.ShowFinaleSummaryClientRpc / WorldBootstrap.ApplyFinaleSummaryNetwork).
        public void ApplyNetworkSummary(string json)
        {
            if (string.IsNullOrEmpty(json)) return; FinaleSummaryData data = null; try { data = JsonUtility.FromJson<FinaleSummaryData>(json); } catch (Exception) { data = null; }
            if (data == null) return; CurrentSummary = data; SummaryFromHost = true;
            if (SummaryOpen) FillSummaryUi(data); else if (_summaryUiBound == false) BuildSummaryUI(); // Если окно уже открыто — мгновенно обновляем текст.
        }

        void OpenSummary(FinaleSummaryData data, bool fromHost)
        {
            CurrentSummary = data; SummaryFromHost = fromHost; SummaryOpen = true; _summaryShownAt = Time.unscaledTime;
            if (!_summaryUiBound) BuildSummaryUI();
            if (_summaryCanvas != null) _summaryCanvas.gameObject.SetActive(true);
            FillSummaryUi(data);
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Курсор свободен для кнопки.
        }

        void UpdateSummaryState()
        {
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; // Держим курсор свободным (PlayerRig.Update мог бы его захватить).
            if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)) OnMenuButtonClicked(); // Enter — тоже возврат в меню.
        }

        void OnMenuButtonClicked()
        {
            Debug.Log("[SummitFinale] Возврат в Главное меню.");
            GameSession.GoToMainMenu(); // Штатный выход: закрывает кооп-сессию, грузит MainMenu.
        }

        // === Визуал катсцены: камера, персонаж, антенна, купол ===
        void ApplyAt(float p)
        {
            if (_player == null || _van == null) return;
            Vector3 up = Vector3.up;
            // Анимация антенны-резонатора: раскрытие → выстрел лучом → затухание после прожига купола.
            float fold = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FoldStartProgress, FoldEndProgress, p));
            float ign = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BeamIgniteProgress, BeamIgniteProgress + 0.014f, p));
            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.205f, 0.26f, p));
            _antennaBeamNow = ign * fade; BeamFiring = _antennaBeamNow > 0.01f;
            DomePierced = p >= DomeHitProgress;
            Vector3 apex = DomeApexWorld;
            ResonatorAntenna antenna = Antenna;
            if (antenna != null) antenna.Tick(fold, _antennaBeamNow, apex, Time.time);
            UpdateDome(p, apex);
            // Персонаж: полный скафандр со шлемом в актуальных цветах профиля, стоит у терминала/антенны.
            if (_body != null)
            {
                if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true);
                _body.SetFirstPerson(false); // Видны голова и шлем (цвета скафандра из профиля уже применены к модели).
                Inventory inv = _player.Inventory;
                _body.SetEquipment(true, inv != null && inv.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), inv != null && inv.HasEquipped((int)EquipmentSlot.Pants, "pants"), inv != null && inv.HasEquipped((int)EquipmentSlot.Shoes, "shoes"), _player.BackpackEquipped);
                _body.transform.position = _player.transform.position; _body.transform.rotation = _player.transform.rotation;
                _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, Time.deltaTime, false, 0f);
            }
            // Камера: плавный облёт по ключевым кадрам вокруг середины между броневиком и персонажем.
            Camera cam = CutsceneCamera; if (cam == null) return; if (!cam.enabled) cam.enabled = true;
            Vector3 f = Vector3.ProjectOnPlane(_van.transform.forward, up); if (f.sqrMagnitude < 0.001f) f = Vector3.forward; f.Normalize(); Vector3 r = Vector3.Cross(up, f);
            Vector3 vanP = _van.transform.position, plP = _player.transform.position;
            Vector3 center = Vector3.Lerp(vanP, plP, 0.38f) + up * 1.45f;
            CamKey k = SampleKey(p); CameraOrbitAngle = k.yaw;
            float yawRad = k.yaw * Mathf.Deg2Rad; Vector3 dir = f * Mathf.Cos(yawRad) + r * Mathf.Sin(yawRad);
            Vector3 camPos = center + dir * k.radius + up * k.height;
            Vector3 tip = antenna != null ? antenna.TipWorldPosition : center + up * 12f;
            float wSum = k.antW + k.domeW; float rest = Mathf.Max(0f, 1f - wSum);
            Vector3 target = center * rest + tip * k.antW + apex * k.domeW + up * k.upOff; // Цель взгляда: пара → антенна → купол.
            Vector3 toT = target - camPos; if (toT.sqrMagnitude < 0.0001f) toT = -dir;
            cam.transform.position = camPos; cam.transform.rotation = Quaternion.LookRotation(toT.normalized, up); cam.fieldOfView = k.fov;
        }

        // Плавная выборка параметров камеры между ключевыми кадрами (сглаживание внутри сегмента).
        static CamKey SampleKey(float p)
        {
            p = Mathf.Clamp01(p);
            if (p <= Keys[0].p) return Keys[0]; if (p >= Keys[Keys.Length - 1].p) return Keys[Keys.Length - 1];
            for (int i = 0; i < Keys.Length - 1; i++)
            {
                if (p <= Keys[i + 1].p)
                {
                    float span = Mathf.Max(0.0001f, Keys[i + 1].p - Keys[i].p); float t = Mathf.Clamp01((p - Keys[i].p) / span); t = t * t * (3f - 2f * t);
                    CamKey a = Keys[i], b = Keys[i + 1]; CamKey r = new CamKey();
                    r.p = p; r.yaw = Mathf.Lerp(a.yaw, b.yaw, t); r.radius = Mathf.Lerp(a.radius, b.radius, t); r.height = Mathf.Lerp(a.height, b.height, t);
                    r.antW = Mathf.Lerp(a.antW, b.antW, t); r.domeW = Mathf.Lerp(a.domeW, b.domeW, t); r.upOff = Mathf.Lerp(a.upOff, b.upOff, t); r.fov = Mathf.Lerp(a.fov, b.fov, t);
                    return r;
                }
            }
            return Keys[Keys.Length - 1];
        }

        // === Магнитный купол в небе: полупрозрачная оболочка + светящиеся рёбра-ленты; прожигается лучом ===
        void BuildDome()
        {
            if (_domeRoot != null) return;
            Vector3 pad = _world != null ? _world.PadCenter : _van.transform.position;
            _domeCenter = new Vector3(pad.x, pad.y - 0.14f, pad.z); // Основание купола — площадка вершины; вершина купола на +DomeRadius.
            GameObject root = new GameObject("MagneticDome"); root.transform.SetParent(transform, false); root.transform.position = _domeCenter; _domeRoot = root.transform;
            _domeShellMat = ResonatorAntenna.MakeAdditive("DomeShellMat", new Color(1.0f, 0.24f, 0.12f, 0.018f), 3040); // Едва заметная энергетическая вуаль (не перекрашивает небо).
            GameObject shell = new GameObject("DomeShell"); shell.transform.SetParent(root.transform, false); shell.AddComponent<MeshFilter>().sharedMesh = BuildHemisphereMesh(DomeRadius, 40, 14); _domeShell = shell.AddComponent<MeshRenderer>(); _domeShell.sharedMaterial = _domeShellMat; _domeShell.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _domeShell.receiveShadows = false; _domeShell.enabled = false; // v1.25: оболочка отключена — купол рисуется светящимися рёбрами и не перекрашивает небо.
            _domeRibbonMat = ResonatorAntenna.MakeAdditive("DomeRibbonMat", new Color(1.9f, 0.42f, 0.14f, 0.58f), 3050);
            GameObject ribs = new GameObject("DomeRibbons"); ribs.transform.SetParent(root.transform, false); ribs.AddComponent<MeshFilter>().sharedMesh = BuildDomeRibbonMesh(DomeRadius); _domeRibbons = ribs.AddComponent<MeshRenderer>(); _domeRibbons.sharedMaterial = _domeRibbonMat; _domeRibbons.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _domeRibbons.receiveShadows = false;
            // Вспышка в точке прожига (аддитивная сфера) + свет + расширяющееся кольцо + искры.
            _domeFlashMat = ResonatorAntenna.MakeAdditive("DomeFlashMat", new Color(2.2f, 4.2f, 5.6f, 0.95f), 3150);
            GameObject fl = RuntimeKit.Primitive(PrimitiveType.Sphere, "DomeHitFlash", root.transform, new Vector3(0f, DomeRadius, 0f), new Vector3(80f, 80f, 80f), _domeFlashMat, Layers.Prop, false); _domeFlash = fl.transform; _domeFlashR = fl.GetComponent<MeshRenderer>(); if (_domeFlashR != null) { _domeFlashR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _domeFlashR.receiveShadows = false; } fl.SetActive(false);
            GameObject dlight = new GameObject("DomeFlashLight"); dlight.transform.SetParent(root.transform, false); dlight.transform.localPosition = new Vector3(0f, DomeRadius, 0f); _domeFlashLight = dlight.AddComponent<Light>(); _domeFlashLight.type = LightType.Point; _domeFlashLight.color = new Color(0.5f, 0.9f, 1f, 1f); _domeFlashLight.range = 2600f; _domeFlashLight.intensity = 0f; _domeFlashLight.shadows = LightShadows.None;
            _domeRingMat = ResonatorAntenna.MakeAdditive("DomeShockRingMat", new Color(0.9f, 2.4f, 3.0f, 0.85f), 3160);
            GameObject ring = new GameObject("DomeShockRing"); ring.transform.SetParent(root.transform, false); ring.transform.localPosition = new Vector3(0f, DomeRadius, 0f); ring.AddComponent<MeshFilter>().sharedMesh = BuildRingMesh(0.84f, 1f, 96); _domeRingR = ring.AddComponent<MeshRenderer>(); _domeRingR.sharedMaterial = _domeRingMat; _domeRingR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _domeRingR.receiveShadows = false; _domeRing = ring.transform; ring.SetActive(false);
            GameObject sp = new GameObject("DomeHitSparks"); sp.transform.SetParent(root.transform, false); sp.transform.localPosition = new Vector3(0f, DomeRadius, 0f); _domeSparks = sp.AddComponent<ParticleSystem>(); _domeSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = _domeSparks.main; main.loop = false; main.playOnAwake = false; main.duration = 2f; main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 3.2f); main.startSpeed = new ParticleSystem.MinMaxCurve(60f, 360f); main.startSize = new ParticleSystem.MinMaxCurve(4f, 12f); main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 2.0f, 2.8f, 0.95f)); main.gravityModifier = 0.05f; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 260; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            ParticleSystem.EmissionModule em = _domeSparks.emission; em.enabled = false; ParticleSystem.ShapeModule sh = _domeSparks.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Hemisphere; sh.radius = 14f; sh.rotation = new Vector3(90f, 0f, 0f);
            ParticleSystem.ColorOverLifetimeModule col = _domeSparks.colorOverLifetime; col.enabled = true; Gradient g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(new Color(0.85f, 1.5f, 2.0f), 0f), new GradientColorKey(new Color(0.35f, 0.85f, 1.2f), 0.45f), new GradientColorKey(new Color(0.9f, 0.35f, 0.12f), 1f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.5f), new GradientAlphaKey(0f, 1f) }); col.color = new ParticleSystem.MinMaxGradient(g);
            ParticleSystemRenderer pr = sp.GetComponent<ParticleSystemRenderer>(); pr.renderMode = ParticleSystemRenderMode.Billboard; pr.sharedMaterial = RuntimeKit.SoftSparkMaterial("DomeSparksMat"); pr.maxParticleSize = 120f; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
            UpdateDome(0f, DomeApexWorld); // Исходное состояние (целый купол).
        }

        // Обновляет состояние купола по прогрессу: до попадания — пульсирует, после — вспышка, кольцо, искры и растворение.
        void UpdateDome(float p, Vector3 apex)
        {
            if (_domeRoot == null) return;
            float hit = p - DomeHitProgress; _domeHitLocal = hit;
            if (hit < 0f)
            {
                DomePierced = false; _domeAlpha = 1f; _domeRoot.gameObject.SetActive(true);
                float pulseIdle = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 3.2f);
                SetAdditiveColor(_domeShellMat, new Color(1.0f, 0.24f, 0.12f, 0.018f * pulseIdle)); SetAdditiveColor(_domeRibbonMat, new Color(1.9f * pulseIdle, 0.42f * pulseIdle, 0.14f * pulseIdle, 0.58f * pulseIdle));
                if (_domeFlash != null && _domeFlash.gameObject.activeSelf) _domeFlash.gameObject.SetActive(false);
                if (_domeRing != null && _domeRing.gameObject.activeSelf) _domeRing.gameObject.SetActive(false);
                if (_domeFlashLight != null) _domeFlashLight.intensity = 0f;
                return;
            }
            DomePierced = true;
            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.095f, hit)); _domeAlpha = fade; // Купол растворяется примерно за 5.4 с.
            if (fade <= 0.001f) { if (_domeRoot.gameObject.activeSelf) _domeRoot.gameObject.SetActive(false); }
            float flash = Mathf.Clamp01(1f - hit / 0.024f); // Яркая вспышка в точке удара (~1.35 с).
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 6f);
            if (_domeShellMat != null) SetAdditiveColor(_domeShellMat, new Color(Mathf.Lerp(1.0f, 0.55f, 1f - fade), Mathf.Lerp(0.24f, 0.85f, 1f - fade), Mathf.Lerp(0.12f, 1.0f, 1f - fade), 0.018f * fade * pulse + 0.02f * flash));
            if (_domeRibbonMat != null) SetAdditiveColor(_domeRibbonMat, new Color(Mathf.Lerp(1.9f, 0.7f, 1f - fade), Mathf.Lerp(0.42f, 1.8f, 1f - fade), Mathf.Lerp(0.14f, 2.4f, 1f - fade), 0.58f * fade * pulse + 0.25f * flash));
            if (_domeFlash != null) { if (!_domeFlash.gameObject.activeSelf) _domeFlash.gameObject.SetActive(true); float s = Mathf.Lerp(52f, 18f, Mathf.Clamp01(hit / 0.024f)); _domeFlash.localScale = new Vector3(s, s, s); if (_domeFlashMat != null) SetAdditiveColor(_domeFlashMat, new Color(2.2f, 4.2f, 5.6f, Mathf.Clamp01(0.35f + flash) * 0.95f)); }
            if (_domeFlashLight != null) _domeFlashLight.intensity = Mathf.Lerp(0f, 9f, flash);
            float rp = Mathf.Clamp01(hit / 0.04f); // Расширяющееся ударное кольцо (~2.2 с).
            if (_domeRing != null)
            {
                if (rp < 1f) { if (!_domeRing.gameObject.activeSelf) _domeRing.gameObject.SetActive(true); float rad = Mathf.Lerp(20f, DomeRadius * 1.08f, rp * rp * (3f - 2f * rp)); _domeRing.localScale = new Vector3(rad, 1f, rad); if (_domeRingMat != null) SetAdditiveColor(_domeRingMat, new Color(0.9f, 2.4f, 3.0f, (1f - rp) * 0.85f)); }
                else if (_domeRing.gameObject.activeSelf) _domeRing.gameObject.SetActive(false);
            }
            if (!_domeSparksEmitted && _domeSparks != null && fade > 0.3f) // Искры/осколки энергии разлетаются от точки прожига.
            {
                _domeSparksEmitted = true; _domeSparks.transform.position = apex; _domeSparks.Play(false); _domeSparks.Emit(170);
            }
        }

        static void SetAdditiveColor(Material m, Color c)
        {
            if (m == null) return; if (m.HasProperty("_Color")) m.SetColor("_Color", c); if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        // Полусфера (верхняя) радиуса r с внешними нормалями.
        static Mesh BuildHemisphereMesh(float r, int lon, int lat)
        {
            int cols = lon + 1, rows = lat + 1; List<Vector3> verts = new List<Vector3>(cols * rows); List<Vector3> norms = new List<Vector3>(cols * rows); List<Vector2> uvs = new List<Vector2>(cols * rows); List<int> tris = new List<int>(lon * lat * 6);
            for (int iy = 0; iy < rows; iy++)
            {
                float phi = (iy / (float)lat) * (Mathf.PI * 0.5f); float y = Mathf.Sin(phi) * r, rr = Mathf.Cos(phi) * r;
                for (int ix = 0; ix < cols; ix++) { float th = (ix / (float)lon) * Mathf.PI * 2f; Vector3 p = new Vector3(Mathf.Cos(th) * rr, y, Mathf.Sin(th) * rr); verts.Add(p); norms.Add(p.normalized); uvs.Add(new Vector2(ix / (float)lon, iy / (float)lat)); }
            }
            for (int iy = 0; iy < lat; iy++) for (int ix = 0; ix < lon; ix++) { int a = iy * cols + ix, b = a + 1, c = a + cols, d = c + 1; tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
            Mesh m = new Mesh { name = "DomeHemisphere" }; m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0); m.bounds = new Bounds(new Vector3(0f, r * 0.5f, 0f), new Vector3(r * 2.1f, r * 2.1f, r * 2.1f)); return m;
        }

        // Светящиеся рёбра купола: широтные кольца + меридианы (ленты шириной несколько метров, аддитивный материал).
        static Mesh BuildDomeRibbonMesh(float r)
        {
            List<Vector3> verts = new List<Vector3>(); List<Vector3> norms = new List<Vector3>(); List<Vector2> uvs = new List<Vector2>(); List<int> tris = new List<int>();
            float[] lats = { 20f, 38f, 55f, 71f, 83f };
            for (int k = 0; k < lats.Length; k++) // Широтные кольца.
            {
                float el = lats[k] * Mathf.Deg2Rad; float w = Mathf.Lerp(5.5f, 2.4f, k / (float)(lats.Length - 1));
                AddRibbon(verts, norms, uvs, tris, t => new Vector3(Mathf.Cos(t) * Mathf.Cos(el) * r, Mathf.Sin(el) * r, Mathf.Sin(t) * Mathf.Cos(el) * r), 96, w, true);
            }
            for (int k = 0; k < 8; k++) // Меридианы от горизонта до вершины.
            {
                float az = k * Mathf.PI * 2f / 8f; AddRibbon(verts, norms, uvs, tris, t => new Vector3(Mathf.Cos(az) * Mathf.Cos(t) * r, Mathf.Sin(t) * r, Mathf.Sin(az) * Mathf.Cos(t) * r), 40, 3.6f, false);
            }
            Mesh m = new Mesh { name = "DomeRibbons" }; m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0); m.bounds = new Bounds(new Vector3(0f, r * 0.5f, 0f), new Vector3(r * 2.1f, r * 2.1f, r * 2.1f)); return m;
        }

        // Добавляет ленту постоянной ширины вдоль параметрической кривой на сфере.
        static void AddRibbon(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris, Func<float, Vector3> path, int steps, float width, bool closed)
        {
            int baseIdx = verts.Count; int n = steps + 1;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)steps; Vector3 p = path(t); Vector3 radial = p.normalized;
                Vector3 prev = path(Mathf.Max(0f, t - 1f / steps)), next = path(Mathf.Min(1f, t + 1f / steps)); Vector3 tangent = (next - prev); if (tangent.sqrMagnitude < 1e-8f) tangent = closed ? new Vector3(0f, 0f, 1f) : new Vector3(0f, 1f, 0f); tangent.Normalize();
                Vector3 side = Vector3.Cross(tangent, radial); if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(radial, Vector3.up); side.Normalize(); side *= width * 0.5f;
                verts.Add(p - side); verts.Add(p + side); norms.Add(radial); norms.Add(radial); uvs.Add(new Vector2(0f, t)); uvs.Add(new Vector2(1f, t));
            }
            for (int i = 0; i < steps; i++) { int a = baseIdx + i * 2, b = a + 1, c = a + 2, d = a + 3; tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
        }

        // Кольцо (плоский annulus в плоскости XZ, радиус 1) для ударной волны.
        static Mesh BuildRingMesh(float inner, float outer, int seg)
        {
            List<Vector3> verts = new List<Vector3>(); List<Vector3> norms = new List<Vector3>(); List<int> tris = new List<int>();
            for (int i = 0; i < seg; i++) { float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg; Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)); int b = verts.Count; verts.Add(d0 * inner); verts.Add(d0 * outer); verts.Add(d1 * inner); verts.Add(d1 * outer); for (int k = 0; k < 4; k++) norms.Add(Vector3.up); tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b + 2); tris.Add(b + 1); tris.Add(b + 3); }
            Mesh m = new Mesh { name = "DomeShockRing" }; m.SetVertices(verts); m.SetNormals(norms); m.SetTriangles(tris, 0); m.bounds = new Bounds(Vector3.zero, new Vector3(2.2f, 0.2f, 2.2f)); return m;
        }

        // === Итоговое окно «ЭКСПЕДИЦИЯ ЗАВЕРШЕНА» ===
        void BuildSummaryUI()
        {
            if (_summaryUiBound) return; _summaryUiBound = true;
            GameObject cgo = new GameObject("FinaleSummaryCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cgo.transform.SetParent(transform, false); _summaryCanvas = cgo.GetComponent<Canvas>(); _summaryCanvas.renderMode = RenderMode.ScreenSpaceOverlay; _summaryCanvas.sortingOrder = 220; // Поверх всего HUD и субтитров.
            CanvasScaler sc = cgo.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920f, 1080f); sc.matchWidthOrHeight = 0.5f;
            UiWidgets.EnsureEventSystem(); // Чтобы кнопка получала клики.
            Font font = RuntimeKit.UiFont();
            RectTransform backdrop = RuntimeKit.UiPanel("Backdrop", cgo.transform, new Color(0.01f, 0.02f, 0.04f, 0.88f), Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero); backdrop.GetComponent<Image>().raycastTarget = true; // Затемняем мир.
            _summaryPanel = RuntimeKit.UiPanel("SummaryPanel", backdrop, new Color(0.035f, 0.06f, 0.105f, 0.97f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 6f), new Vector2(1160f, 800f));
            Image panelImg = _summaryPanel.GetComponent<Image>(); panelImg.raycastTarget = true;
            // Акцентные линии и боковые грани.
            RectTransform topLine = RuntimeKit.UiPanel("TopLine", _summaryPanel, new Color(0.32f, 0.86f, 0.98f, 0.95f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(0f, 4f)); topLine.GetComponent<Image>().raycastTarget = false;
            RectTransform topAccent = RuntimeKit.UiPanel("TopAccent", _summaryPanel, new Color(0.97f, 0.68f, 0.33f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(240f, 4f)); topAccent.GetComponent<Image>().raycastTarget = false;
            RectTransform leftLine = RuntimeKit.UiPanel("LeftLine", _summaryPanel, new Color(0.32f, 0.86f, 0.98f, 0.45f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 0f)); leftLine.GetComponent<Image>().raycastTarget = false;
            RectTransform rightLine = RuntimeKit.UiPanel("RightLine", _summaryPanel, new Color(0.32f, 0.86f, 0.98f, 0.45f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(3f, 0f)); rightLine.GetComponent<Image>().raycastTarget = false;

            _summaryTitle = RuntimeKit.UiText("Title", _summaryPanel, "ЭКСПЕДИЦИЯ ЗАВЕРШЕНА", font, 46, new Color(0.93f, 0.97f, 1f, 1f), TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -86f), new Vector2(-40f, -24f), true);
            _summarySubtitle = RuntimeKit.UiText("Subtitle", _summaryPanel, "«ГЕЛИОС»: МАГНИТНЫЙ КУПОЛ ПРОЖЖЁН · ЭКИПАЖ ГОТОВ К ЭВАКУАЦИИ", font, 18, new Color(0.97f, 0.68f, 0.33f, 1f), TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -122f), new Vector2(-40f, -88f));
            RectTransform sep = RuntimeKit.UiPanel("Separator", _summaryPanel, new Color(0.32f, 0.86f, 0.98f, 0.35f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 1f)); sep.GetComponent<Image>().raycastTarget = false; sep.anchoredPosition = new Vector2(0f, -138f);

            // Левая колонка: статистика забега.
            Text statsHeader = RuntimeKit.UiText("StatsHeader", _summaryPanel, "ИТОГИ ЭКСПЕДИЦИИ", font, 18, new Color(0.45f, 0.86f, 1f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(64f, -196f), new Vector2(560f, -164f));
            _summaryStats = RuntimeKit.UiText("Stats", _summaryPanel, "", font, 25, new Color(0.95f, 0.95f, 0.93f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(64f, -376f), new Vector2(620f, -206f));
            _summaryStats.lineSpacing = 1.32f; _summaryStats.horizontalOverflow = HorizontalWrapMode.Wrap; _summaryStats.verticalOverflow = VerticalWrapMode.Overflow;
            // Правая колонка: вклад игроков.
            Text playersHeader = RuntimeKit.UiText("PlayersHeader", _summaryPanel, "ВКЛАД ЭКИПАЖА", font, 18, new Color(0.45f, 0.86f, 1f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(660f, -196f), new Vector2(1100f, -164f));
            _summaryPlayers = RuntimeKit.UiText("Players", _summaryPanel, "", font, 21, new Color(0.90f, 0.94f, 0.98f, 1f), TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(660f, -500f), new Vector2(1108f, -206f));
            _summaryPlayers.lineSpacing = 1.22f; _summaryPlayers.horizontalOverflow = HorizontalWrapMode.Wrap; _summaryPlayers.verticalOverflow = VerticalWrapMode.Overflow;

            RectTransform bottomLine = RuntimeKit.UiPanel("BottomLine", _summaryPanel, new Color(0.32f, 0.86f, 0.98f, 0.30f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 156f), new Vector2(-96f, 1f)); bottomLine.GetComponent<Image>().raycastTarget = false;
            // Кнопка возврата в Главное меню.
            RectTransform btnRt = RuntimeKit.UiPanel("MenuButton", _summaryPanel, new Color(0.97f, 0.68f, 0.33f, 1f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(470f, 68f));
            Image btnImg = btnRt.GetComponent<Image>(); _summaryButton = btnRt.gameObject.AddComponent<Button>(); _summaryButton.targetGraphic = btnImg; _summaryButton.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = _summaryButton.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1f, 0.92f, 0.80f, 1f); cb.pressedColor = new Color(0.82f, 0.56f, 0.26f, 1f); cb.selectedColor = Color.white; cb.fadeDuration = 0.08f; _summaryButton.colors = cb;
            _summaryButton.onClick.AddListener(OnMenuButtonClicked);
            _summaryButtonLabel = RuntimeKit.UiText("Label", btnRt, "В ГЛАВНОЕ МЕНЮ", font, 25, new Color(0.06f, 0.09f, 0.14f, 1f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            Text hint = RuntimeKit.UiText("Hint", _summaryPanel, "Enter — вернуться в Главное меню · прогресс экспедиции сохранён", font, 14, new Color(0.62f, 0.70f, 0.80f, 0.9f), TextAnchor.MiddleCenter, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(40f, 24f), new Vector2(-40f, 52f));
            cgo.SetActive(false); // Показываем только по завершении аудио.
        }

        // Заполняет окно итогов данными (одинаково у хоста и клиентов).
        static string FormatTime(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds)); int h = s / 3600, m = (s % 3600) / 60, sec = s % 60;
            return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m:00}:{sec:00}";
        }

        void FillSummaryUi(FinaleSummaryData data)
        {
            if (data == null || !_summaryUiBound) return;
            if (_summaryTitle != null) _summaryTitle.text = "ЭКСПЕДИЦИЯ ЗАВЕРШЕНА";
            if (_summarySubtitle != null) _summarySubtitle.text = "«ГЕЛИОС»: МАГНИТНЫЙ КУПОЛ ПРОЖЖЁН · ЭКИПАЖ ГОТОВ К ЭВАКУАЦИИ";
            if (_summaryStats != null)
            {
                _summaryStats.text = $"Время в пути:  {FormatTime(data.elapsedSeconds)}\n" +
                                     $"Пережито бурь:  {data.stormsSurvived}\n" +
                                     $"Собрано кристаллов:  {data.totalCrystals}  (квота {data.quotaCrystals})\n" +
                                     $"Собрано проб грунта/ресурсов:  {data.totalSamples}  (квота {data.quotaSamples})";
            }
            if (_summaryPlayers != null)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                if (data.players != null && data.players.Length > 0)
                {
                    for (int i = 0; i < data.players.Length; i++)
                    {
                        FinalePlayerStat ps = data.players[i]; if (ps == null) continue;
                        string nm = string.IsNullOrWhiteSpace(ps.name) ? (ps.host ? "Пилот" : "Напарник") : ps.name;
                        sb.Append("• ").Append(nm).Append(ps.host ? "  (хост)" : "").Append("\n   кристаллы: ").Append(ps.crystals).Append("   ·   пробы: ").Append(ps.samples).Append("\n");
                    }
                }
                else sb.Append("• Пилот\n   кристаллы: ").Append(data.totalCrystals).Append("   ·   пробы: ").Append(data.totalSamples).Append("\n");
                _summaryPlayers.text = sb.ToString();
            }
        }
    }
}
