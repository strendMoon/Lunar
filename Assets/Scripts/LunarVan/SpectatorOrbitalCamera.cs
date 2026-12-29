using System.Collections.Generic; // List.
using Unity.Netcode; // NetworkManager.
using UnityEngine; // Unity API.
using UnityEngine.InputSystem; // Mouse.
using UnityEngine.UI; // Canvas, Text, Image.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.15: орбитальная камера наблюдателя для погибшего игрока в кооперативе. Камера вращается строго по сфере фиксированного
    /// радиуса (5 м) вокруг живой цели (напарник + Vector3.up * 1.6), Pitch ограничен [-10°..+75°], Yaw — 360°.
    /// Защита от проваливания: Physics.SphereCast от точки цели к камере по слоям земли (Terrain), воды (Water=4), скал/декора (Prop),
    /// броневика (Van) и ступеней (Step) подтягивает камеру ближе; дополнительный зажим по высоте рельефа не даёт уйти под карту.
    /// </summary>
    public class SpectatorOrbitalCamera : MonoBehaviour
    {
        // --- Публичные константы (строгие правила орбиты) ---
        public const float OrbitRadiusFixed = 5.0f; // Фиксированный радиус орбиты (4,5–5,5 м).
        public const float TargetHeadOffset = 1.6f; // Точка привязки над живым напарником: target + Vector3.up * 1.6.
        public const float MinPitchDegrees = -10f; // Нижний предел наклона (в пределах −15°..+5°, камера не уходит под землю).
        public const float MaxPitchDegrees = 75f; // Верхний предел наклона (до +75°).
        public const float CollisionRadius = 0.30f; // Радиус сферы SphereCast (камера не заходит в текстуры).
        public const float MinDistance = 0.90f; // Минимальная дистанция при упоре в стену/землю (камера не в голове у напарника).
        public const float GroundClearance = 0.30f; // Последний предохранитель: не ниже рельефа + 0.30 м.
        public const float WaterClearance = 0.35f; // v1.16: камера никогда не ныряет под воду — не ниже уровня океана + 0.35 м.
        public const float DefaultYaw = 28f, DefaultPitch = 22f; // Стартовый ракурс (3/4 сзади-сверху).
        // Слои столкновений: земля (Terrain), вода (встроенный слой 4), скалы/декор (Prop), броневик (Van), ступени (Step).
        public const int CollisionMask = (1 << Layers.Terrain) | (1 << Layers.Water) | (1 << Layers.Prop) | (1 << Layers.Van) | (1 << Layers.Step);

        /// <summary>Живой напарник — цель орбитальной камеры (корень модели + ник для плашки).</summary>
        public struct SpectatorTarget
        {
            public Transform Root; // Корень удалённого игрока/модели.
            public string Nickname; // Ник для плашки «Напарник: [Ник]».
            public SpectatorTarget(Transform root, string nickname) { Root = root; Nickname = string.IsNullOrWhiteSpace(nickname) ? "Напарник" : nickname.Trim(); } // Конструктор.
        }

        // --- Публичное состояние (для DeathSystem, UI и тестов) ---
        public bool IsActive { get; private set; } // Активен ли режим наблюдателя.
        public float OrbitRadius => OrbitRadiusFixed; // Фиксированный радиус.
        public float OrbitYaw { get; private set; } = DefaultYaw; // Азимут вокруг цели (0..360).
        public float OrbitPitch { get; private set; } = DefaultPitch; // Наклон: + — камера выше цели, − — ниже горизонтали.
        public float CurrentDistance { get; private set; } = OrbitRadiusFixed; // Текущая применённая дистанция (после SphereCast).
        public float AllowedDistance { get; private set; } = OrbitRadiusFixed; // Разрешённая SphereCast дистанция (до плавного сглаживания).
        public float DesiredDistance => OrbitRadiusFixed; // Желаемая дистанция на свободной орбите.
        public Vector3 TargetPivot { get; private set; } // Мировая точка привязки (target + up*1.6).
        public Vector3 CameraPosition => _camera != null ? _camera.transform.position : Vector3.zero; // Фактическая позиция камеры.
        public int TargetIndex => _targetIndex; // Индекс текущей цели в списке живых.
        public int LivingTargetCount => _targets.Count; // Число живых напарников.
        public bool HasLivingTargets => _targets.Count > 0; // Есть ли за кем наблюдать.
        public string CurrentTargetName => _targetIndex >= 0 && _targetIndex < _targets.Count ? _targets[_targetIndex].Nickname : ""; // Ник текущей цели.
        public string HudText => _hudText != null ? _hudText.text : ""; // Текст верхней плашки (для тестов).
        public string HudHintText => _hintText != null ? _hintText.text : ""; // Подсказка переключения (если напарников > 1).
        public bool HudVisible => _hudRoot != null && _hudRoot.gameObject.activeSelf; // Видима ли плашка наблюдателя.
        public bool LastSphereCastHit { get; private set; } // Последний SphereCast что-то встретил (диагностика/тесты).
        public bool LastWaterClamp { get; private set; } // v1.16: последний кадр камера была приподнята над поверхностью океана.
        public Transform CurrentTargetTransform => _targetIndex >= 0 && _targetIndex < _targets.Count ? _targets[_targetIndex].Root : null; // Текущая цель.
        public bool HasExternalTargets => _hasExternalTargets; // v1.52: задан ли внешний/тестовый список целей (для проверок DeathSystem).
        public float HudTopOffset { get; private set; } = 22f; // v1.52: отступ верхней плашки наблюдателя от верхнего края, px.

        // --- Внутреннее состояние ---
        WorldBootstrap _world; // Мир.
        PlayerRig _player; // Локальный (погибший) игрок.
        Camera _camera; // Камера игрока, которой управляет наблюдатель.
        readonly List<SpectatorTarget> _targets = new List<SpectatorTarget>(); // Актуальный список живых целей.
        List<SpectatorTarget> _externalTargets; // Внешний/тестовый список целей (null — берём живых напарников из CoopNetwork).
        bool _hasExternalTargets; // Задан ли внешний список (даже пустой).
        int _targetIndex = -1; // Текущая цель.
        float _smoothedDistance = OrbitRadiusFixed, _distanceVelocity; // Плавная дистанция и скорость сглаживания.
        Vector3 _lastPivot; // Кэш точки привязки.
        GameObject _hudRoot; // Корневой объект HUD наблюдателя (Canvas).
        RectTransform _hudPlate, _hintPlate; // Плашка и подсказка.
        Text _hudText, _hintText; // Тексты HUD.
        Image _hudAccent; // Акцентная полоска плашки.

        // Инициализация: камера игрока + HUD наблюдателя.
        public void Initialize(WorldBootstrap world, PlayerRig player)
        {
            _world = world; _player = player; _camera = player != null ? player.PlayerCamera : null; if (_camera == null) _camera = GetComponent<Camera>(); // Камера.
            BuildHud(); // Верхняя плашка «РЕЖИМ НАБЛЮДЕНИЯ • Напарник: [Ник]».
            Deactivate(); // Изначально выключено.
        }

        // Строит компактный HUD наблюдателя (Canvas поверх HUD, но ниже меню паузы/экрана поражения).
        void BuildHud()
        {
            if (_hudRoot != null) return; // Уже построен.
            _hudRoot = new GameObject("SpectatorHUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)); // Отдельный Canvas.
            if (_world != null) _hudRoot.transform.SetParent(_world.transform, false); // Живёт вместе с миром.
            Canvas canvas = _hudRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 250; // Ниже паузы (300) и поражения (400), выше HUD (100).
            CanvasScaler scaler = _hudRoot.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920f, 1080f); scaler.matchWidthOrHeight = 0.5f; // 1920×1080.
            Color plateBg = new Color(0.035f, 0.06f, 0.10f, 0.88f); // Полупрозрачная тёмная плашка.
            _hudPlate = RuntimeKit.UiPanel("SpectatorPlate", _hudRoot.transform, plateBg, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(620f, 46f)); // Плашка сверху по центру.
            Image plateImg = _hudPlate.GetComponent<Image>(); if (plateImg != null) plateImg.raycastTarget = false; // Плашка не перехватывает клики.
            _hudAccent = RuntimeKit.UiPanel("Accent", _hudPlate, new Color(0.42f, 0.86f, 1f, 0.95f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(4f, 0f)).GetComponent<Image>(); // Голубая полоска слева.
            _hudAccent.raycastTarget = false; // Не перехватывает мышь.
            _hudText = RuntimeKit.UiText("SpectatorText", _hudPlate, "", RuntimeKit.UiFont(), 17, new Color(0.94f, 0.96f, 1f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(14f, 2f), new Vector2(-14f, -2f)); // Главный текст плашки.
            _hudText.raycastTarget = false; // Клики ЛКМ/ПКМ уходят в орбитальный обзор/переключение.
            _hintPlate = RuntimeKit.UiPanel("SpectatorHint", _hudRoot.transform, new Color(0.035f, 0.06f, 0.10f, 0.72f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -74f), new Vector2(620f, 30f)); // Подсказка переключения.
            Image hintImg = _hintPlate.GetComponent<Image>(); if (hintImg != null) hintImg.raycastTarget = false; // Подсказка не перехватывает клики.
            _hintText = RuntimeKit.UiText("HintText", _hintPlate, "", RuntimeKit.UiFont(), 14, new Color(0.72f, 0.84f, 0.94f), TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(10f, 1f), new Vector2(-10f, -1f)); // Текст подсказки.
            _hintText.raycastTarget = false; // Не перехватывает клики.
            _hintPlate.gameObject.SetActive(false); // Показывается только при 2+ живых напарниках.
            _hudRoot.SetActive(false); // Скрыт до активации режима.
        }

        // v1.52: сдвигает HUD наблюдателя вниз, чтобы он не перекрывал верхний баннер «ВЫ ПОГИБЛИ» (плашка на 46 px, подсказка через 6 px).
        public void SetHudTopOffset(float plateTopPixels)
        {
            HudTopOffset = plateTopPixels; // Запоминаем отступ.
            if (_hudPlate != null) _hudPlate.anchoredPosition = new Vector2(0f, -plateTopPixels); // Основная плашка.
            if (_hintPlate != null) _hintPlate.anchoredPosition = new Vector2(0f, -(plateTopPixels + 52f)); // Подсказка переключения под ней.
        }

        // Включает режим наблюдателя: сбрасывает ракурс, выбирает живого напарника, показывает плашку.
        public void Activate()
        {
            if (_camera == null) return; // Нет камеры.
            IsActive = true; OrbitYaw = DefaultYaw; OrbitPitch = DefaultPitch; // Стартовый ракурс.
            _smoothedDistance = OrbitRadiusFixed; _distanceVelocity = 0f; CurrentDistance = OrbitRadiusFixed; AllowedDistance = OrbitRadiusFixed; // Сброс дистанции.
            if (_hudRoot != null) _hudRoot.SetActive(true); // Показываем HUD.
            RefreshLivingTargets(); UpdateHud(); // Живые напарники и плашка.
            if (GameUI.IsAnyUIOpen) return; // Открыт UI — курсор остаётся свободным.
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; // Захват мыши для орбитального вращения.
        }

        // Выключает режим наблюдателя (экран поражения или возрождение/новый мир).
        public void Deactivate()
        {
            IsActive = false; _targetIndex = -1; _targets.Clear(); _distanceVelocity = 0f; // Сброс.
            if (_hudRoot != null) _hudRoot.SetActive(false); // Прячем плашку.
        }

        // Внешний/тестовый список целей (null — автоматически брать живых напарников из CoopNetwork).
        public void SetExternalTargets(List<SpectatorTarget> targets)
        {
            _hasExternalTargets = targets != null; // Задан ли список.
            _externalTargets = _hasExternalTargets ? new List<SpectatorTarget>(targets) : null; // Копия.
            RefreshLivingTargets(); UpdateHud(); // Сразу применяем.
        }

        // v1.41: есть ли в кооп-сессии живой напарник (даже если его удалённое состояние ещё не успело прийти после спавна/загрузки).
        // Пока жив хоть один член экипажа, DeathSystem не должен показывать экран поражения преждевременно.
        public bool HasLivingCoopTeammates()
        {
            if (_hasExternalTargets) // Тестовый/внешний список целей.
            {
                if (_externalTargets != null) for (int i = 0; i < _externalTargets.Count; i++) if (_externalTargets[i].Root != null) return true;
                return false;
            }
            NetworkManager nm = NetworkManager.Singleton; if (nm == null || !nm.IsListening) return false; // Не в сетевой сессии.
            ulong localId = nm.LocalClientId; IReadOnlyList<ulong> ids = nm.ConnectedClientsIds; // Подключённые клиенты.
            if (ids == null) return false;
            for (int i = 0; i < ids.Count; i++)
            {
                ulong id = ids[i]; if (id == localId) continue; // Свой клиент.
                CoopPlayerNetwork p = CoopNetwork.FindProxy(id); // Прокси напарника на этой машине.
                if (p == null) return true; // Клиент подключён, его префаб ещё спавнится — считаем живым (без преждевременного поражения).
                if (p.OwnerClientId != id) return true; // Защита от рассогласования идентификаторов.
                if (!p.RemoteDead) return true; // Живой напарник.
            }
            return false; // Подключённых живых напарников нет (все мертвы/отключились).
        }

        // Автоматический сбор живых напарников: удалённые сетевые игроки (не владелец, есть состояние, не мертвы).
        public bool RefreshLivingTargets()
        {
            string prevName = CurrentTargetName; Transform prevRoot = CurrentTargetTransform; // Запоминаем текущую цель.
            _targets.Clear(); // Пересобираем.
            if (_hasExternalTargets) // Внешний/тестовый список.
            {
                if (_externalTargets != null) for (int i = 0; i < _externalTargets.Count; i++) { SpectatorTarget t = _externalTargets[i]; if (t.Root != null) _targets.Add(t); } // Только живые Transform.
            }
            else // Реальная кооп-сессия.
            {
                NetworkManager nm = NetworkManager.Singleton; // Сетевой менеджер.
                if (nm != null && nm.IsListening) // Только в активной сетевой сессии.
                {
                    ulong localId = nm.LocalClientId; // Локальный клиент.
                    foreach (CoopPlayerNetwork p in CoopNetwork.AllProxies) // Все сетевые игроки на этой машине.
                    {
                        if (p == null || p.OwnerClientId == localId) continue; // Свой префаб пропускаем.
                        if (!p.HasRemoteState || p.RemoteDead) continue; // Нет координат или напарник тоже погиб — не цель.
                        _targets.Add(new SpectatorTarget(p.transform, p.RemoteNickname)); // Живой напарник.
                    }
                }
            }
            // Сохраняем текущую цель, если она всё ещё жива; иначе выбираем первую/по индексу.
            int idx = -1; if (prevRoot != null) for (int i = 0; i < _targets.Count; i++) if (_targets[i].Root == prevRoot) { idx = i; break; } // Поиск прежней цели.
            if (idx >= 0) _targetIndex = idx; else if (_targets.Count > 0) _targetIndex = Mathf.Clamp(_targetIndex < 0 ? 0 : _targetIndex, 0, _targets.Count - 1); else _targetIndex = -1; // Новая цель.
            UpdateHud(); // Плашка всегда соответствует выбранной цели.
            return _targets.Count > 0; // Есть ли живые.
        }

        // Обновляет текст верхней плашки и подсказку переключения.
        void UpdateHud()
        {
            if (_hudText != null)
            {
                if (_targetIndex >= 0 && _targetIndex < _targets.Count) _hudText.text = "РЕЖИМ НАБЛЮДЕНИЯ • Напарник: " + _targets[_targetIndex].Nickname; // Строгий формат плашки.
                else _hudText.text = HasLivingCoopTeammates() ? "РЕЖИМ НАБЛЮДЕНИЯ • ожидание напарника…" : ""; // v1.41: напарник жив, но его состояние ещё догружается.
            }
            if (_hintText != null && _hintPlate != null) // Подсказка только при нескольких живых.
            {
                bool multi = _targets.Count > 1; _hintPlate.gameObject.SetActive(multi); // Показ.
                if (multi) _hintText.text = $"ЛКМ — следующий напарник / вернуться к телу ({_targetIndex + 1}/{_targets.Count})"; // v1.52: ЛКМ листает живых и возвращает на своё тело.
            }
        }

        // Переключение цели по ЛКМ (вперёд) / ПКМ (назад) или программно (тесты).
        public bool NextTarget() => SwitchTarget(1); // Следующий живой напарник.
        public bool PreviousTarget() => SwitchTarget(-1); // Предыдущий живой напарник.
        public bool SwitchTarget(int delta)
        {
            RefreshLivingTargets(); int n = _targets.Count; if (n <= 1) return false; // Нечего переключать.
            _targetIndex = ((_targetIndex < 0 ? 0 : _targetIndex) + delta + n) % n; // По кругу.
            _distanceVelocity = 0f; _smoothedDistance = OrbitRadiusFixed; // Новый напарник — свежая орбита.
            UpdateHud(); // Плашка с новым ником.
            ApplyOrbitCamera(0.0001f, true); // Сразу переставляем камеру к новой цели (без пропуска кадра).
            return true; // Переключились.
        }

        // Устанавливает углы орбиты (Yaw нормализуется в 0..360, Pitch ограничивается [-10°..+75°]).
        public void SetOrbitAngles(float yawDegrees, float pitchDegrees)
        {
            OrbitYaw = Mathf.Repeat(yawDegrees, 360f); // Влево/вправо на 360° без ограничений.
            OrbitPitch = Mathf.Clamp(pitchDegrees, MinPitchDegrees, MaxPitchDegrees); // Жёсткий предел вверх/вниз.
        }

        // Принудительно пересчитывает камеру (для тестов/телепортов): dt<=0 — мгновенно.
        public void RefreshCameraNow()
        {
            RefreshLivingTargets(); ApplyOrbitCamera(0.0001f, true); // Без сглаживания.
        }

        void Update()
        {
            if (!IsActive) return; // Режим выключен.
            RefreshLivingTargets(); // Живые напарники могли измениться (гибель/выход/подключение).
            if (_targets.Count == 0) return; // Нет целей — DeathSystem переключит на экран поражения.
            if (GameUI.IsAnyUIOpen) return; // Открыт рюкзак/пауза/настройки — мышь не захватываем, камеру не крутим.
            if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked; // Захват мыши.
            if (Cursor.visible) Cursor.visible = false; // Курсор скрыт.
            Vector2 md = GameSettings.ReadMouseDelta(); // Дельта мыши (учитывает SimMouseDelta в тестах).
            if (md.sqrMagnitude > 0f) // Вращение строго по сфере: Yaw 360°, Pitch с зажимом.
            {
                OrbitYaw = Mathf.Repeat(OrbitYaw + GameSettings.MouseLookYawDelta(md.x), 360f); // Азимут вокруг напарника.
                OrbitPitch = Mathf.Clamp(OrbitPitch - GameSettings.MouseLookPitchDelta(md.y), MinPitchDegrees, MaxPitchDegrees); // Наклон (мышь вверх — камера выше).
            }
            // v1.52: ЛКМ/ПКМ-переключение (своё тело → живые напарники → своё тело) централизованно обрабатывает DeathSystem.
        }

        void LateUpdate()
        {
            if (!IsActive) return; // Режим выключен.
            if (_targets.Count == 0) return; // Нет целей.
            ApplyOrbitCamera(Time.unscaledDeltaTime, false); // Позиция/поворот после интерполяции удалённых игроков.
        }

        // Считает позицию камеры строго на сфере радиуса 5 м вокруг pivot с защитой SphereCast и плавным подтягиванием.
        void ApplyOrbitCamera(float dt, bool immediate)
        {
            if (_camera == null || _targetIndex < 0 || _targetIndex >= _targets.Count) return; // Нет камеры/цели.
            Transform target = _targets[_targetIndex].Root; if (target == null) return; // Цель исчезла.
            Vector3 pivot = target.position + Vector3.up * TargetHeadOffset; // Точка над головой/центром напарника.
            Quaternion orbit = Quaternion.Euler(OrbitPitch, OrbitYaw, 0f); // Сферические углы.
            Vector3 dir = orbit * Vector3.back; // Единичное направление от цели к камере (радиус сохраняется).
            float desired = OrbitRadiusFixed; // Фиксированный радиус 5 м.
            float allowed = desired; bool hitAny = false; // Разрешённая дистанция.
            // Обязательный SphereCast от точки цели к камере по слоям земли, воды, скал/декора, броневика и ступеней.
            if (Physics.SphereCast(pivot, CollisionRadius, dir, out RaycastHit hit, desired, CollisionMask, QueryTriggerInteraction.Ignore))
            {
                hitAny = true; // Упёрлись в препятствие.
                allowed = hit.distance <= 0.001f ? MinDistance : Mathf.Clamp(hit.distance - 0.03f, MinDistance, desired); // Подтягиваем камеру ближе, оставляя зазор.
            }
            LastSphereCastHit = hitAny; AllowedDistance = allowed; TargetPivot = pivot; _lastPivot = pivot; // Диагностика/тесты.
            if (immediate || dt <= 0.00005f) { _smoothedDistance = allowed; _distanceVelocity = 0f; } // Мгновенный пересчёт.
            else // Плавное подтягивание/возврат дистанции.
            {
                float smoothTime = allowed < _smoothedDistance ? 0.05f : 0.22f; // Внутрь — быстрее (не заходим в текстуры), наружу — плавно.
                _smoothedDistance = Mathf.SmoothDamp(_smoothedDistance, allowed, ref _distanceVelocity, smoothTime, Mathf.Infinity, Mathf.Max(0.0001f, dt));
            }
            CurrentDistance = Mathf.Clamp(Mathf.Min(_smoothedDistance, allowed), MinDistance, desired); // Жёсткий предел: никогда не дальше разрешённого SphereCast.
            Vector3 camPos = pivot + dir * CurrentDistance; // Строго на сфере радиуса CurrentDistance.
            // Последний предохранитель от проваливания под карту/в воду: камера никогда не ниже рельефа + зазор и не ниже уровня океана + 0.35 м.
            LastWaterClamp = false; // Сброс диагностики.
            float waterMin = PlanetTerrain.WaterLevel + WaterClearance; // Уровень токсичного океана (−20 м) + запас.
            float groundMin = -100000f; float minCamY = waterMin; // Минимум по воде; по рельефу уточним ниже.
            if (_world != null && _world.Planet != null) { groundMin = _world.Planet.SurfaceHeight(camPos.x, camPos.z) + GroundClearance; minCamY = Mathf.Max(waterMin, groundMin); } // Рельеф суши/дна.
            if (camPos.y < minCamY) { LastWaterClamp = camPos.y < waterMin && waterMin >= groundMin; camPos.y = minCamY; } // Жёсткая защита от ныряния под воду/карту.
            Vector3 look = pivot - camPos; if (look.sqrMagnitude < 1e-6f) look = -dir; // Взгляд на напарника.
            _camera.enabled = true; // Камера активна.
            _camera.transform.position = camPos; // Мировая позиция (камера может быть дочерней игроку — SetPosition не нужен).
            _camera.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up); // Взгляд в точку привязки.
        }

        void OnDestroy()
        {
            if (_hudRoot != null) Destroy(_hudRoot); // Убираем HUD вместе с компонентом.
        }
    }
}
