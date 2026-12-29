using System; // Action, Serializable.
using UnityEngine; // MonoBehaviour, Mathf, Random, Range, Header.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Тип мелкого сбоя электроники броневика (Quirk).</summary>
    public enum VehicleQuirk
    {
        None = 0, // Сбоя нет.
        InteriorFlicker = 1, // Мерцает свет в салоне.
        ShutterOpen = 2, // Самопроизвольно приоткрывается одна бронешторка.
        HeadlightDrop = 3 // Временно падает мощность внешних фар.
    }

    /// <summary>
    /// Энергосистема лунного броневика (v0.25): заряд батареи 0–100%, расход на движение двигателя (зависит от газа/скорости/подъёма),
    /// фары/свет салона/герметизацию/радар, плавная заправка лунными кристаллами (+22% за 1.2 с) и мгновенная энергоячейками (+65%),
    /// предупреждение при 20%, блокировка двигателя при 0%, защита салона от радиации и сбои электроники.
    /// Все звуки идут через Sfx в группу SFX; состояние сохраняется и синхронизируется по сети.
    /// </summary>
    public class VehiclePowerSystem : MonoBehaviour
    {
        [Header("Энергосистема броневика")]
        [Range(0f, 100f)] [Tooltip("Текущий заряд батареи, 0–100%.")]
        public float chargePercent // v1.74: в коопе заряд хранится в серверной NetworkVariable<float> BatteryCharge (VanNetworkSync), в соло — в локальном резерве.
        {
            get { return NetworkBatteryActive ? Van.NetSync.BatteryCharge.Value : _soloCharge; } // Клиенты/хост читают единую серверную переменную.
            set
            {
                float v = Mathf.Clamp(value, 0f, 100f); // 0..100%.
                if (NetworkBatteryActive) { if (Van.NetSync.IsServerSide) Van.NetSync.ServerSetBatteryCharge(v); } // В сети пишет только сервер.
                else _soloCharge = v; // Соло — локальное поле.
            }
        }
        [Tooltip("Расход на включённые внешние фары, %/с.")]
        public float headlightsDrainPerSecond = 0.12f;
        [Tooltip("Расход на внутреннее освещение салона, %/с.")]
        public float interiorLightsDrainPerSecond = 0.05f;
        [Tooltip("Расход на систему фильтрации/герметизации во время бури (на пике), %/с.")]
        public float sealingDrainPerSecond = 0.25f;
        [Tooltip("Расход на ретро-экран «Радар / Ночное видение» при работе, %/с (v0.24).")]
        public float radarDrainPerSecond = 0.04f;
        [Tooltip("Минимальный расход работающего двигателя на холостом ходу (машина стоит, фары выключены), %/с (v0.25).")]
        public float engineIdleDrainPerSecond = 0.006f;
        [Tooltip("Максимальная добавка расхода двигателя при полном газе и максимальной скорости, %/с (v0.25).")]
        public float engineDriveDrainPerSecond = 0.026f;
        [Tooltip("Насколько увеличивается расход двигателя на крутом подъёме (доля от 0..1, v0.25).")]
        public float uphillDrainBonus = 0.30f;
        [Tooltip("Сколько процентов заряда даёт один лунный кристалл (20–25%, v0.25).")]
        public float crystalChargePercent = 22f;
        [Tooltip("Сколько процентов заряда даёт одна скрафченная энергоячейка (60–75%, v0.25).")]
        public float energyCellChargePercent = 65f;
        [Tooltip("За сколько секунд кристалл плавно отдаёт свой заряд (v0.25).")]
        public float crystalRechargeSeconds = 1.2f;
        [Tooltip("Порог предупреждения о низком заряде, % (v0.25).")]
        public float lowBatteryWarningPercent = 20f;
        [Tooltip("Интервал повторного короткого звукового сигнала низкого заряда, сек (v0.25).")]
        public float lowBatteryBeepInterval = 3.5f;
        [Tooltip("Порог низкого заряда: ниже него фары тускнеют, а при нуле защита салона пропадает.")]
        public float lowPowerThreshold = 15f;

        [Header("Сбои электроники (Quirks / износ)")]
        [Range(0f, 1f)] [Tooltip("Шанс сбоя при сильном ударе о скалы/декорации.")]
        public float quirkChanceOnImpact = 0.35f;
        [Range(0f, 1f)] [Tooltip("Шанс сбоя при наступлении пика лунной бури.")]
        public float quirkChanceOnStorm = 0.25f;
        [Tooltip("Минимальная скорость удара (м/с), при которой возможен сбой.")]
        public float impactThreshold = 4f;
        [Tooltip("Длительность сбоя, секунд (после чего электроника сама восстанавливается).")]
        public float quirkDurationSeconds = 8f;
        [Tooltip("Время иммунитета к новым сбоям после сброса на щитке предохранителей, сек.")]
        public float resetImmunitySeconds = 20f;

        // --- Ссылки и состояние ---
        public VanRig Van { get; private set; } // Броневик-владелец.
        public bool HeadlightsOn = true; // Внешние фары включены (тумблер на приборке).
        public bool InteriorLightsOn = true; // Внутреннее освещение включено (тумблер на приборке).
        public bool SealingActive { get; private set; } // Работает ли система фильтрации/герметизации в бурю.
        public bool HasPower => chargePercent > 0.01f; // Есть ли заряд.
        public bool EngineLocked => !HasPower; // v0.25: при 0% двигатель заглушен и заблокирован до первой заправки.
        public float PowerFactor => Mathf.Clamp01(chargePercent / Mathf.Max(1f, lowPowerThreshold)); // 0 при нуле, 1 при заряде >= порога.
        public float HeadlightFactor => HeadlightsOn ? PowerFactor * (ActiveQuirk == VehicleQuirk.HeadlightDrop ? 0.32f : 1f) : 0f; // Множитель яркости фар с учётом сбоя.
        public float InteriorFactor => InteriorLightsOn ? Mathf.Clamp01(chargePercent / Mathf.Max(1f, lowPowerThreshold * 0.5f)) : 0f; // Множитель яркости света салона.
        public float CabinProtectionLeak => Mathf.Clamp01(1f - chargePercent / Mathf.Max(1f, lowPowerThreshold)) * 0.45f; // Утечка радиации в салон при разряде (0…0.45).
        public VehicleQuirk ActiveQuirk { get; private set; } // Текущий сбой.
        public float QuirkTimeLeft { get; private set; } // Остаток сбоя, сек.
        public int QuirkCount { get; private set; } // Сколько сбоев случилось (для тестов/статистики).
        public bool QuirkActive => ActiveQuirk != VehicleQuirk.None && QuirkTimeLeft > 0f; // Идёт ли сбой.
        public float Quirk01 => QuirkActive ? Mathf.Clamp01(QuirkTimeLeft / Mathf.Max(0.01f, quirkDurationSeconds)) : 0f; // Доля оставшегося времени.
        public float GeneratorGlow { get; private set; } // 0..1 — подсветка/свечение энергоприёмника после заправки.
        public float ImmunityLeft => _immunity; // Остаток иммунитета после сброса.
        public float ConnectionSpark { get; private set; } // Короткая вспышка/искра при сбое (для визуала).
        public float LastDrainPerSecond { get; private set; } // Текущий суммарный расход, %/с (для тестов/отладки).
        // --- v0.25: двигатель, низкий заряд, плавная заправка ---
        public bool EngineOn { get; private set; } // Работает ли двигатель (водитель за рулём и есть заряд).
        public float Throttle01 { get; private set; } // Нормализованный газ 0..1.
        public float DriveSpeed01 { get; private set; } // Нормализованная скорость 0..1.
        public float Uphill01 { get; private set; } // Крутизна подъёма 0..1 (вдоль направления движения).
        public float EngineLoad01 { get; private set; } // Нагрузка двигателя 0..1 (газ/скорость без учёта подъёма).
        public float EngineDrainPerSecond { get; private set; } // Расход двигателя, %/с (с учётом подъёма).
        public bool LowBatteryWarning { get; private set; } // Активно ли предупреждение <=20%.
        public int LowBatteryBeepCount { get; private set; } // Сколько раз пискнул сигнал низкого заряда.
        public float PendingCharge { get; private set; } // Остаток плавной зарядки от кристаллов, %.
        public bool IsRechargeActive => PendingCharge > 0.001f; // Идёт ли плавная заправка кристаллом.
        public float RechargeRatePerSecond => _rechargeRatePerSecond; // Текущая скорость плавной заправки, %/с.
        public int RechargeCounter { get; private set; } // Счётчик заправок (синхронизируется по сети для звука/свечения).
        public int LastRechargeType { get; private set; } // 0 — нет, 1 — кристалл, 2 — энергоячейка.

        // --- События ---
        public event Action<VehicleQuirk> OnQuirkStarted; // Начался сбой (VanRig применяет визуал/шторки).
        public event Action OnQuirkCleared; // Сбой снят/прошёл (VanRig возвращает шторки/свет).
        public event Action OnCrystalCharged; // Кристалл/энергоячейка зарядили батарею (локально или по сети).
        public event Action OnQuirkRefreshed; // Сброс на щитке (звук/подсветка).
        public event Action OnLowBatteryWarning; // Заряд впервые опустился до 20% и ниже (v0.25).
        public event Action OnBatteryDepleted; // Батарея села в ноль, двигатель заглушен (v0.25).

        float _soloCharge = 100f; // v1.74: резерв заряда для одиночной игры (в коопе источник — BatteryCharge NetworkVariable).
        bool _remoteChargeRequestPending; // v1.74: у клиента уже отправлен запрос заправки и ждёт ответа сервера.
        public bool NetworkBatteryActive => Van != null && Van.NetSync != null && Van.NetSync.IsNetworkActive; // v1.74: активна ли серверная NetworkVariable заряда.
        public bool RemoteChargeRequestPending => _remoteChargeRequestPending; // v1.74: ожидается ответ сервера на заправку.
        public void BeginRemoteChargeRequest() { _remoteChargeRequestPending = true; } // v1.74: запрос отправлен.
        public void CancelRemoteChargeRequest() { _remoteChargeRequestPending = false; } // v1.74: ответ получен/сброс.
        public void SyncBatteryToNetwork() // v1.74: сервер публикует текущий заряд в BatteryCharge (при привязке/загрузке).
        {
            if (NetworkBatteryActive && Van.NetSync.IsServerSide) Van.NetSync.ServerSetBatteryCharge(chargePercent); // Запись в NetworkVariable.
        }
        float _immunity; // Иммунитет к сбоям после сброса.
        bool _stormActivePrev; // Пик бури в прошлом кадре (для одноразового броска шанса).
        bool _stormQuirkRolled; // Бросок шанса сбоя на текущую бурю уже сделан.
        float _pendingCharge; // Остаток плавной зарядки, %.
        float _rechargeRatePerSecond; // Скорость плавной зарядки, %/с.
        float _lowBeepTimer; // Таймер периодического писка низкого заряда.
        bool _engineWasDead; // В прошлом кадре не было заряда (для одноразового события).
        bool _initializedOnce; // Чтобы не сбрасывать сохранённый заряд при повторной инициализации.

        // Создаёт/инициализирует систему (вызывается из VanRig после сборки визуала).
        public void Initialize(VanRig van)
        {
            Van = van; // Запоминаем броневик.
            if (!NetworkBatteryActive) chargePercent = Mathf.Clamp(chargePercent, 0f, 100f); // Нормализуем заряд (соло).
            if (chargePercent <= 0f && !_initializedOnce) chargePercent = 100f; // Первый запуск — полный бак.
            SyncBatteryToNetwork(); // v1.74: сервер публикует стартовый заряд в BatteryCharge.
            _initializedOnce = true; // Инициализировано.
            ActiveQuirk = VehicleQuirk.None; QuirkTimeLeft = 0f; QuirkCount = 0; _immunity = 0f; GeneratorGlow = 0f; // Сброс.
            EngineOn = false; Throttle01 = 0f; DriveSpeed01 = 0f; Uphill01 = 0f; EngineLoad01 = 0f; EngineDrainPerSecond = 0f; // Двигатель.
            LowBatteryWarning = chargePercent <= lowBatteryWarningPercent + 0.001f; LowBatteryBeepCount = 0; _lowBeepTimer = 0f; // Предупреждение.
            PendingCharge = 0f; _pendingCharge = 0f; _rechargeRatePerSecond = 0f; RechargeCounter = 0; LastRechargeType = 0; // Заправка.
            _engineWasDead = !HasPower; // Стартовое состояние блокировки.
        }

        // v1.42: сброс энергосистемы для новой экспедиции (перезапуск сцены переиспользует постоянный сетевой броневик).
        public void ResetForNewExpedition()
        {
            chargePercent = 100f; // Полный заряд (в коопе — серверная BatteryCharge).
            _remoteChargeRequestPending = false; // v1.74: сброс ожидания запроса заправки.
            HeadlightsOn = true; InteriorLightsOn = true; // Тумблеры включены по умолчанию.
            ActiveQuirk = VehicleQuirk.None; QuirkTimeLeft = 0f; QuirkCount = 0; _immunity = 0f; GeneratorGlow = 0f; ConnectionSpark = 0f; // Без сбоев.
            EngineOn = false; Throttle01 = 0f; DriveSpeed01 = 0f; Uphill01 = 0f; EngineLoad01 = 0f; EngineDrainPerSecond = 0f; LastDrainPerSecond = 0f; // Двигатель.
            LowBatteryWarning = false; LowBatteryBeepCount = 0; _lowBeepTimer = 0f; // Предупреждение.
            _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; RechargeCounter = 0; LastRechargeType = 0; // Заправка.
            _engineWasDead = false; _stormActivePrev = false; _stormQuirkRolled = false; SealingActive = false; _initializedOnce = true; // Флаги.
        }

        // v0.25: задаёт нагрузку двигателя на текущем кадре (вызывается VanRig перед Tick).
        // throttleInput — газ -1..1; forwardSpeed — скорость вперёд, м/с; maxSpeed — максимальная скорость; uphill01 — 0..1 крутизна подъёма; engineOn — зажигание/водитель за рулём.
        public void SetDriveState(float throttleInput, float forwardSpeed, float maxSpeed, float uphill01, bool engineOn = true)
        {
            Throttle01 = Mathf.Clamp01(Mathf.Abs(throttleInput)); // Газ.
            DriveSpeed01 = maxSpeed > 0.1f ? Mathf.Clamp01(Mathf.Abs(forwardSpeed) / maxSpeed) : 0f; // Скорость.
            Uphill01 = Mathf.Clamp01(uphill01); // Подъём.
            EngineOn = engineOn && HasPower; // Двигатель работает только при заряде и включённом зажигании.
            float baseLoad = Mathf.Clamp01(0.55f * Throttle01 + 0.45f * DriveSpeed01); // Обороты/нагрузка от газа и скорости.
            EngineLoad01 = baseLoad; // Публично (0..1).
            EngineDrainPerSecond = EngineOn // Если двигатель работает.
                ? engineIdleDrainPerSecond + engineDriveDrainPerSecond * baseLoad * (1f + uphillDrainBonus * Uphill01) // Холостой ход + динамическая часть + надбавка за подъём.
                : 0f; // Иначе двигатель не тратит энергию.
        }

        // Главный тик энергосистемы и сбоев (вызывается из VanRig.Update каждый кадр).
        public void Tick(float dt, bool stormActive, float stormVisual)
        {
            if (dt <= 0f) return; // Пауза.
            ConnectionSpark = Mathf.MoveTowards(ConnectionSpark, 0f, dt / 0.35f); // Искра сбоя гаснет.
            if (_immunity > 0f) _immunity = Mathf.Max(0f, _immunity - dt); // Иммунитет после сброса.
            bool simulateCharge = !NetworkBatteryActive || Van.NetSync.IsServerSide; // v1.74: заряд симулирует только сервер (или соло), клиенты читают BatteryCharge.
            // --- v0.25: плавная докрутка заряда от кристалла (GeneratorGlow держится, пока идёт заправка) ---
            if (_pendingCharge > 0.0001f && simulateCharge) // Есть отложенный заряд.
            {
                float add = Mathf.Min(_pendingCharge, _rechargeRatePerSecond * dt); // Порция за кадр.
                _pendingCharge = Mathf.Max(0f, _pendingCharge - add); PendingCharge = _pendingCharge; // Остаток.
                chargePercent = Mathf.Min(100f, chargePercent + add); // Плавно пополняем батарею (сервер → BatteryCharge).
                if (_pendingCharge <= 0.0001f) { _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; } // Завершили.
                GeneratorGlow = 1f; // Реактор светится всё время заправки.
            }
            else GeneratorGlow = Mathf.MoveTowards(GeneratorGlow, 0f, dt / 1.8f); // Плавно гаснет после зарядки.
            // --- Расход заряда: двигатель + фары + свет салона + фильтрация/герметизация в бурю + радар ---
            float stormLoad = Mathf.Max(stormActive ? 1f : 0f, Mathf.Clamp01(stormVisual)); // Нагрузка от бури (подход/пик).
            SealingActive = stormLoad > 0.05f && HasPower; // Фильтрация/герметизация работает только при заряде.
            float drain = 0f; // Суммарный расход.
            if (HasPower && simulateCharge) // Пока есть заряд (расход считает только сервер/соло).
            {
                if (EngineDrainPerSecond > 0f) drain += EngineDrainPerSecond; // v0.25: расход двигателя на движение/холостой ход.
                if (HeadlightsOn) drain += Mathf.Max(0f, headlightsDrainPerSecond); // Фары.
                if (InteriorLightsOn) drain += Mathf.Max(0f, interiorLightsDrainPerSecond); // Свет салона.
                if (stormLoad > 0.05f) drain += Mathf.Max(0f, sealingDrainPerSecond) * stormLoad; // Герметизация в бурю.
                if (Van != null && Van.RadarScreenOn) drain += Mathf.Max(0f, radarDrainPerSecond); // Ретро-экран радара/ночного видения (v0.24).
                chargePercent = Mathf.Clamp(chargePercent - drain * dt, 0f, 100f); // Списываем.
            }
            LastDrainPerSecond = drain; // Для тестов/отладки.
            // --- v0.25: предупреждение о низком заряде (<=20%): короткий сигнал в SFX + событие для мигания индикатора ---
            bool lowNow = chargePercent <= lowBatteryWarningPercent + 0.001f; // Порог 20% (включая 0).
            if (lowNow && !LowBatteryWarning) // Пересекли порог сверху вниз.
            {
                LowBatteryWarning = true; _lowBeepTimer = 0f; LowBatteryBeepCount++; PlayLowBatteryBeep(); OnLowBatteryWarning?.Invoke(); // Сигнал и событие.
                if (Van != null && Van.World != null && Van.World.UI != null) Van.World.UI.Toast($"Заряд батареи ниже {Mathf.RoundToInt(lowBatteryWarningPercent)}% — заправьтесь у энергоприёмника кристаллом (+{Mathf.RoundToInt(crystalChargePercent)}%) или энергоячейкой (+{Mathf.RoundToInt(energyCellChargePercent)}%)", 4f); // Подсказка.
            }
            else if (!lowNow) { LowBatteryWarning = false; _lowBeepTimer = 0f; } // Заряд восстановлен.
            if (LowBatteryWarning && HasPower && dt > 0f) // Периодический короткий сигнал, пока заряд низкий.
            {
                _lowBeepTimer += dt; // Копим.
                if (_lowBeepTimer >= Mathf.Max(0.5f, lowBatteryBeepInterval)) { _lowBeepTimer = 0f; LowBatteryBeepCount++; PlayLowBatteryBeep(); } // Повторный сигнал.
            }
            // --- v0.25: полная разрядка (0%) — двигатель заглушен, одноразовое событие/сообщение ---
            bool deadNow = !HasPower; // Заряд 0.
            if (deadNow && !_engineWasDead) // Только что села батарея.
            {
                OnBatteryDepleted?.Invoke(); // Событие (визуал/тест).
                if (Van != null && Van.World != null && Van.World.UI != null) Van.World.UI.Toast("Батарея разряжена: двигатель заглушен, фары и свет погасли. Зарядите у энергоприёмника кристаллом или энергоячейкой.", 5f); // Сообщение.
            }
            _engineWasDead = deadNow; // Запоминаем.
            // --- Таймер активного сбоя ---
            if (ActiveQuirk != VehicleQuirk.None) // Сбой идёт.
            {
                QuirkTimeLeft -= dt; // Тикает.
                if (QuirkTimeLeft <= 0f) ClearQuirk(false); // Самопроизвольное восстановление.
            }
            // --- Шанс сбоя при наступлении пика бури (один бросок на бурю) ---
            if (stormActive && !_stormActivePrev) _stormQuirkRolled = false; // Новая буря.
            if (stormActive && !_stormQuirkRolled) // Первый кадр пика.
            {
                _stormQuirkRolled = true; // Бросок сделан.
                if (HasPower && !QuirkActive && _immunity <= 0f && UnityEngine.Random.value < Mathf.Clamp01(quirkChanceOnStorm)) TryTriggerQuirk(VehicleQuirk.None, "пик бури"); // Возможный сбой.
            }
            _stormActivePrev = stormActive; // Запоминаем фазу.
        }

        // Короткий предупреждающий сигнал низкого заряда через 3D SFX у приборки.
        void PlayLowBatteryBeep()
        {
            if (Van == null) return; // Нет броневика.
            Vector3 pos = Van.DashboardRoot != null ? Van.DashboardRoot.position : Van.transform.position + Vector3.up * 2f; // Источник у приборной панели.
            Sfx.PlaySpatial(SfxId.LowBatteryWarning, pos, 0.65f, 1f, 0.8f, 14f, Van.transform, 0.01f); // Группа SFX.
        }

        // Пытается запустить случайный сбой (или принудительно заданный тип). Возвращает true, если сбой начался.
        public bool TryTriggerQuirk(VehicleQuirk forced = VehicleQuirk.None, string reason = "")
        {
            if (QuirkActive || _immunity > 0f || !HasPower) return false; // Уже идёт сбой/иммунитет/нет питания.
            VehicleQuirk q = forced; // Тип сбоя.
            if (q == VehicleQuirk.None) q = (VehicleQuirk)UnityEngine.Random.Range(1, 4); // Случайный из трёх.
            ActiveQuirk = q; QuirkTimeLeft = Mathf.Max(1f, quirkDurationSeconds); QuirkCount++; ConnectionSpark = 1f; // Запускаем.
            Sfx.PlaySpatial(SfxId.QuirkZap, Van != null ? Van.transform.position + Vector3.up * 2.1f : transform.position, 0.55f, 1f, 1.2f, 14f, Van != null ? Van.transform : transform); // Звук сбоя (SFX, 3D).
            OnQuirkStarted?.Invoke(q); // Визуал/шторки применяет VanRig.
            if (Van != null && Van.World != null && Van.World.UI != null) // Сообщение игроку.
            {
                string text = q == VehicleQuirk.InteriorFlicker ? "Сбой электроники: мерцает свет в салоне" : (q == VehicleQuirk.ShutterOpen ? "Сбой электроники: приоткрылась бронешторка окна" : "Сбой электроники: упала мощность фар"); // Текст.
                Van.World.UI.Toast(text + (string.IsNullOrEmpty(reason) ? " — сбросьте на щитке предохранителей (E)" : " (" + reason + ") — сбросьте на щитке предохранителей (E)"), 5f); // Тост.
            }
            return true; // Сбой начался.
        }

        // Принудительно задаёт сбой (для тестов/сценариев).
        public bool ForceQuirk(VehicleQuirk type) { _immunity = 0f; return TryTriggerQuirk(type, "принудительно"); }

        // Снимает текущий сбой; reset = true — ручной сброс на щитке (даёт иммунитет и звук).
        public void ClearQuirk(bool reset)
        {
            bool had = ActiveQuirk != VehicleQuirk.None; // Был ли сбой.
            ActiveQuirk = VehicleQuirk.None; QuirkTimeLeft = 0f; // Снимаем.
            if (reset) { _immunity = Mathf.Max(0f, resetImmunitySeconds); OnQuirkRefreshed?.Invoke(); } // Иммунитет и событие сброса.
            if (had) OnQuirkCleared?.Invoke(); // Возвращаем шторки/свет.
        }

        // Сбрасывает сбои со щитка предохранителей (удержание E 1–2 с или ремкомплект).
        public void ResetQuirks()
        {
            ClearQuirk(true); // Снять сбой + иммунитет.
        }

        // Уведомление о сильном ударе машины (OnCollisionEnter / тесты). Возвращает true, если сбой сработал.
        public bool NotifyHardImpact(float impactSpeed)
        {
            if (impactSpeed < impactThreshold) return false; // Недостаточно сильный удар.
            if (QuirkActive || _immunity > 0f || !HasPower) return false; // Сбой уже идёт/иммунитет.
            if (UnityEngine.Random.value < Mathf.Clamp01(quirkChanceOnImpact)) return TryTriggerQuirk(VehicleQuirk.None, "удар"); // Шанс сбоя.
            return false; // Не сработало.
        }

        // Зарядка от лунного кристалла (E у энергоприёмника): v1.74 — сначала проверка заряда и начисление,
        // и только после успешного начисления списание кристалла из инвентаря (при 100% кристалл не тратится).
        public bool TryChargeFromCrystal(Inventory inventory, out float added)
        {
            added = 0f; // Прирост (целевой, с учётом плавности).
            if (inventory == null) return false; // Нет инвентаря.
            if (chargePercent >= 100f - 0.001f) return false; // Батарея уже на 100% — кристалл не тратим.
            float room = 100f - chargePercent - _pendingCharge; // Сколько ещё влезет с учётом уже запланированного заряда.
            if (room <= 0.001f) return false; // Батарея уже полна/заряд в процессе.
            if (inventory.Count("crystal") <= 0) return false; // Нужен добытый кристалл.
            float amount = Mathf.Min(Mathf.Max(1f, crystalChargePercent), room); // +22% (в пределах 100%).
            float starter = Mathf.Min(amount * 0.08f, room); // Небольшая стартовая порция сразу (чтобы заряд начал расти в тот же кадр).
            float beforeCharge = chargePercent, beforePending = _pendingCharge, beforeRate = _rechargeRatePerSecond; // Для отката при сбое списания.
            chargePercent = Mathf.Min(100f, chargePercent + starter); // 1) Начисляем заряд (сервер → BatteryCharge).
            float rest = amount - starter; // Остаток отдаётся плавно.
            _pendingCharge += rest; PendingCharge = _pendingCharge; // Плавный запас.
            _rechargeRatePerSecond = Mathf.Max(_rechargeRatePerSecond, crystalChargePercent / Mathf.Max(0.05f, crystalRechargeSeconds)); // Скорость ~22%/1.2 с.
            if (!inventory.Remove("crystal", 1)) // 2) Только после успешного начисления списываем кристалл.
            {
                chargePercent = beforeCharge; _pendingCharge = beforePending; PendingCharge = beforePending; _rechargeRatePerSecond = beforeRate; // Откат.
                return false; // Предмет не списан — заряд не начислен.
            }
            added = amount; // Целевой прирост.
            RechargeCounter++; LastRechargeType = 1; // Счётчик для сети (звук/свечение у клиентов).
            GeneratorGlow = 1f; // Яркая подсветка приёмника.
            OnCrystalCharged?.Invoke(); // Событие (визуальный импульс).
            if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.85f, 1f, 1.5f, 22f, Van.transform); // Звук энергетической подпитки (SFX, 3D).
            return true; // Успех.
        }

        // Зарядка от скрафченной энергоячейки (E у энергоприёмника): мгновенно +65% (v1.74: проверка → начисление → списание).
        public bool TryChargeFromEnergyCell(Inventory inventory, out float added)
        {
            added = 0f; // Прирост.
            if (inventory == null) return false; // Нет инвентаря.
            if (chargePercent >= 100f - 0.001f) return false; // Батарея уже на 100%.
            if (inventory.Count("energy_cell") <= 0) return false; // Нужна энергоячейка.
            float before = chargePercent; // До.
            chargePercent = Mathf.Min(100f, chargePercent + Mathf.Max(1f, energyCellChargePercent)); // 1) Начисляем +65% (сервер → BatteryCharge).
            added = chargePercent - before; // Прирост.
            if (!inventory.Remove("energy_cell", 1)) // 2) Только после успешного начисления списываем энергоячейку.
            {
                chargePercent = before; added = 0f; // Откат.
                if (chargePercent >= 99.5f) { _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; }
                return false;
            }
            if (chargePercent >= 99.5f) { _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; } // Полный бак — остаток плавной зарядки не нужен.
            RechargeCounter++; LastRechargeType = 2; // Счётчик для сети.
            GeneratorGlow = 1f; // Яркий импульс реактора.
            OnCrystalCharged?.Invoke(); // Событие (визуальный импульс).
            if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.95f, 1.22f, 1.5f, 24f, Van.transform); // Энергетический импульс (SFX, 3D).
            return true; // Успех.
        }

        // v1.43/v1.74: серверная зарядка энергоприёмника по ServerRpc (сначала проверка BatteryCharge < 100 и начисление, списание — на клиенте после успеха).
        public float ServerAddCharge(int kind)
        {
            if (kind == 1) // Кристалл: плавно +22% за ~1.2 c.
            {
                if (chargePercent >= 100f - 0.001f) return 0f; // Батарея уже на 100% — не тратим кристалл.
                float room = 100f - chargePercent - _pendingCharge; if (room <= 0.001f) return 0f; // Нет места (полная/уже заряжается до 100%).
                float amount = Mathf.Min(Mathf.Max(1f, crystalChargePercent), room); // +22% в пределах 100%.
                float starter = Mathf.Min(amount * 0.08f, room); // Небольшая стартовая порция сразу.
                chargePercent = Mathf.Min(100f, chargePercent + starter); // Старт.
                float rest = amount - starter; _pendingCharge += rest; PendingCharge = _pendingCharge; // Плавный остаток.
                _rechargeRatePerSecond = Mathf.Max(_rechargeRatePerSecond, crystalChargePercent / Mathf.Max(0.05f, crystalRechargeSeconds)); // Скорость.
                RechargeCounter++; LastRechargeType = 1; GeneratorGlow = 1f; OnCrystalCharged?.Invoke(); // Счётчик/свечение/событие.
                if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.85f, 1f, 1.5f, 22f, Van.transform); // Звук.
                return amount; // Прирост.
            }
            if (kind == 2) // Энергоячейка: мгновенно +65%.
            {
                if (chargePercent >= 100f - 0.001f) return 0f; // Полная.
                float before = chargePercent; chargePercent = Mathf.Min(100f, chargePercent + Mathf.Max(1f, energyCellChargePercent)); // Мгновенно (сервер → BatteryCharge).
                if (chargePercent >= 99.5f) { _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; } // Полный бак.
                RechargeCounter++; LastRechargeType = 2; GeneratorGlow = 1f; OnCrystalCharged?.Invoke(); // Счётчик/свечение/событие.
                if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.95f, 1.22f, 1.5f, 24f, Van.transform); // Звук.
                return chargePercent - before; // Прирост.
            }
            return 0f; // Неизвестный тип.
        }

        // v1.74: мгновенный звук/свечение приёмника у клиента-инициатора после успешного начисления на сервере.
        // Счётчик заправки фиксируем сразу, чтобы более поздний снимок систем не проиграл звук повторно.
        public void ApplyRemoteRechargeFeedback(int kind, int rechargeCounter)
        {
            if (rechargeCounter <= RechargeCounter) return; // v1.74: этот импульс уже показан (например, пришёл снимком раньше) — без дубля звука.
            RechargeCounter = rechargeCounter; // Синхронизируем счётчик.
            LastRechargeType = Mathf.Clamp(kind, 1, 2); // Тип заправки.
            GeneratorGlow = 1f; // Свечение реактора.
            OnCrystalCharged?.Invoke(); // Визуальный импульс.
            if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), kind == 2 ? 0.95f : 0.85f, kind == 2 ? 1.22f : 1f, 1.5f, kind == 2 ? 24f : 22f, Van.transform); // Звук переработки (SFX, 3D).
        }

        // Списывает заряд батареи на дополнительную нагрузку (например, форсаж). Возвращает false, если заряда не хватает.
        public bool TrySpendCharge(float amountPercent)
        {
            if (amountPercent <= 0f) return true; // Ничего не списываем.
            if (chargePercent + 0.001f < amountPercent) return false; // Недостаточно заряда.
            chargePercent = Mathf.Clamp(chargePercent - amountPercent, 0f, 100f); // Списываем.
            return true; // Успех.
        }

        // --- Сетевая синхронизация и сохранение состояния энергосистемы ---
        [Serializable]
        public struct PowerNetworkState
        {
            public float chargePercent; // Заряд батареи.
            public bool headlightsOn; // Тумблер фар.
            public bool interiorLightsOn; // Тумблер света салона.
            public int activeQuirk; // Активный сбой (0–3).
            public float quirkTimeLeft; // Остаток сбоя.
            public float generatorGlow; // Подсветка/свечение приёмника.
            public bool engineLocked; // v0.25: двигатель заблокирован (заряд 0%).
            public int rechargeCounter; // v0.25: счётчик заправок (синхронизация звука/анимации).
            public int rechargeType; // v0.25: 0 — нет, 1 — кристалл, 2 — энергоячейка.
        }

        // Снимок состояния для хоста/сети/сохранения.
        public PowerNetworkState CaptureState()
        {
            return new PowerNetworkState
            {
                chargePercent = chargePercent, headlightsOn = HeadlightsOn, interiorLightsOn = InteriorLightsOn, // Заряд/тумблеры.
                activeQuirk = (int)ActiveQuirk, quirkTimeLeft = QuirkTimeLeft, generatorGlow = GeneratorGlow, // Сбой/свечение.
                engineLocked = EngineLocked, rechargeCounter = RechargeCounter, rechargeType = LastRechargeType // v0.25: блокировка/заправка.
            }; // Снимок.
        }

        // Применяет состояние от хоста/из сохранения (без запуска событий сбоя; при новой заправке — звук/свечение у клиента).
        // v1.74: applyBattery=false — сетевой снимок систем (не затирает заряд в BatteryCharge и не сбрасывает серверную плавную зарядку).
        public void ApplyState(PowerNetworkState s, bool applyBattery = true)
        {
            bool net = NetworkBatteryActive; // Активна ли серверная NetworkVariable заряда.
            bool serverSnapshot = net && !applyBattery && Van.NetSync.IsServerSide; // Сервер не перезатирает свои поля батареи снимком клиента.
            int prevRecharge = RechargeCounter; // Предыдущий счётчик заправок.
            if (applyBattery || !net) chargePercent = Mathf.Clamp(s.chargePercent, 0f, 100f); // Заряд: соло/загрузка; в сети источник — BatteryCharge.
            HeadlightsOn = s.headlightsOn; InteriorLightsOn = s.interiorLightsOn; // Тумблеры.
            ActiveQuirk = (VehicleQuirk)Mathf.Clamp(s.activeQuirk, 0, 3); // Сбой.
            QuirkTimeLeft = ActiveQuirk == VehicleQuirk.None ? 0f : Mathf.Max(0f, s.quirkTimeLeft); // Таймер.
            if (!serverSnapshot) // Поля заправки/свечения (на сервере в сетевом снимке не трогаем).
            {
                GeneratorGlow = Mathf.Clamp01(s.generatorGlow); // Подсветка.
                _pendingCharge = 0f; PendingCharge = 0f; _rechargeRatePerSecond = 0f; // Локальную плавную зарядку сбрасываем.
                RechargeCounter = Mathf.Max(0, s.rechargeCounter); LastRechargeType = Mathf.Clamp(s.rechargeType, 0, 2); // v0.25.
            }
            LowBatteryWarning = chargePercent <= lowBatteryWarningPercent + 0.001f; _lowBeepTimer = 0f; _engineWasDead = !HasPower; // Предупреждение/блокировка по текущему заряду.
            bool newRecharge = !applyBattery && !serverSnapshot && RechargeCounter > prevRecharge && s.rechargeCounter > 0; // Хост только что заправил батарею (сетевой снимок).
            if (newRecharge && Van != null) // Синхронизируем анимацию/звук заправки у клиентов.
            {
                GeneratorGlow = Mathf.Max(GeneratorGlow, 1f); // Свечение реактора.
                OnCrystalCharged?.Invoke(); // Событие импульса.
                Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.85f, LastRechargeType == 2 ? 1.22f : 1f, 1.5f, 22f, Van.transform); // Звук энергетического импульса (SFX).
            }
        }
    }
}
