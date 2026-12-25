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
    /// Энергосистема лунного броневика: заряд батареи 0–100%, расход на фары/свет салона/герметизацию в бурю,
    /// зарядка от лунных кристаллов через энергоприёмник, защита салона от радиации (при нуле заряда пропадает)
    /// и система настраиваемых мелких сбоев электроники (мерцание света, приоткрытая шторка, просадка фар).
    /// Все звуки новых устройств идут через Sfx в группу SFX; состояние сохраняется и синхронизируется по сети.
    /// </summary>
    public class VehiclePowerSystem : MonoBehaviour
    {
        [Header("Энергосистема броневика")]
        [Range(0f, 100f)] [Tooltip("Текущий заряд батареи, 0–100%.")]
        public float chargePercent = 100f; // Заряд батареи.
        [Tooltip("Расход на включённые внешние фары, %/с.")]
        public float headlightsDrainPerSecond = 0.12f;
        [Tooltip("Расход на внутреннее освещение салона, %/с.")]
        public float interiorLightsDrainPerSecond = 0.05f;
        [Tooltip("Расход на систему фильтрации/герметизации во время бури (на пике), %/с.")]
        public float sealingDrainPerSecond = 0.25f;
        [Tooltip("Расход на ретро-экран «Радар / Ночное видение» при работе, %/с (v0.24).")]
        public float radarDrainPerSecond = 0.04f;
        [Tooltip("Сколько процентов заряда даёт один лунный кристалл.")]
        public float crystalChargePercent = 35f;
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
        public float PowerFactor => Mathf.Clamp01(chargePercent / Mathf.Max(1f, lowPowerThreshold)); // 0 при нуле, 1 при заряде >= порога.
        public float HeadlightFactor => HeadlightsOn ? PowerFactor * (ActiveQuirk == VehicleQuirk.HeadlightDrop ? 0.32f : 1f) : 0f; // Множитель яркости фар с учётом сбоя.
        public float InteriorFactor => InteriorLightsOn ? Mathf.Clamp01(chargePercent / Mathf.Max(1f, lowPowerThreshold * 0.5f)) : 0f; // Множитель яркости света салона.
        public float CabinProtectionLeak => Mathf.Clamp01(1f - chargePercent / Mathf.Max(1f, lowPowerThreshold)) * 0.45f; // Утечка радиации в салон при разряде (0…0.45).
        public VehicleQuirk ActiveQuirk { get; private set; } // Текущий сбой.
        public float QuirkTimeLeft { get; private set; } // Остаток сбоя, сек.
        public int QuirkCount { get; private set; } // Сколько сбоев случилось (для тестов/статистики).
        public bool QuirkActive => ActiveQuirk != VehicleQuirk.None && QuirkTimeLeft > 0f; // Идёт ли сбой.
        public float Quirk01 => QuirkActive ? Mathf.Clamp01(QuirkTimeLeft / Mathf.Max(0.01f, quirkDurationSeconds)) : 0f; // Доля оставшегося времени.
        public float GeneratorGlow { get; private set; } // 0..1 — подсветка энергоприёмника после зарядки.
        public float ImmunityLeft => _immunity; // Остаток иммунитета после сброса.
        public float ConnectionSpark { get; private set; } // Короткая вспышка/искра при сбое (для визуала).
        public float LastDrainPerSecond { get; private set; } // Текущий расход, %/с (для тестов/отладки).

        // --- События ---
        public event Action<VehicleQuirk> OnQuirkStarted; // Начался сбой (VanRig применяет визуал/шторки).
        public event Action OnQuirkCleared; // Сбой снят/прошёл (VanRig возвращает шторки/свет).
        public event Action OnCrystalCharged; // Кристалл зарядил батарею.
        public event Action OnQuirkRefreshed; // Сброс на щитке (звук/подсветка).

        float _immunity; // Иммунитет к сбоям после сброса.
        bool _stormActivePrev; // Пик бури в прошлом кадре (для одноразового броска шанса).
        bool _stormQuirkRolled; // Бросок шанса сбоя на текущую бурю уже сделан.

        // Создаёт/инициализирует систему (вызывается из VanRig после сборки визуала).
        public void Initialize(VanRig van)
        {
            Van = van; // Запоминаем броневик.
            chargePercent = Mathf.Clamp(chargePercent, 0f, 100f); // Нормализуем заряд.
            if (chargePercent <= 0f && !_initializedOnce) chargePercent = 100f; // Первый запуск — полный бак.
            _initializedOnce = true; // Инициализировано.
            ActiveQuirk = VehicleQuirk.None; QuirkTimeLeft = 0f; QuirkCount = 0; _immunity = 0f; GeneratorGlow = 0f; // Сброс.
        }
        bool _initializedOnce; // Чтобы не сбрасывать сохранённый заряд при повторной инициализации.

        // Главный тик энергосистемы и сбоев (вызывается из VanRig.Update каждый кадр).
        public void Tick(float dt, bool stormActive, float stormVisual)
        {
            if (dt <= 0f) return; // Пауза.
            GeneratorGlow = Mathf.MoveTowards(GeneratorGlow, 0f, dt / 1.8f); // Плавно гаснет подсветка приёмника.
            ConnectionSpark = Mathf.MoveTowards(ConnectionSpark, 0f, dt / 0.35f); // Искра сбоя гаснет.
            if (_immunity > 0f) _immunity = Mathf.Max(0f, _immunity - dt); // Иммунитет после сброса.
            // --- Расход заряда: фары + свет салона + фильтрация/герметизация в бурю ---
            float stormLoad = Mathf.Max(stormActive ? 1f : 0f, Mathf.Clamp01(stormVisual)); // Нагрузка от бури (подход/пик).
            SealingActive = stormLoad > 0.05f && HasPower; // Фильтрация/герметизация работает только при заряде.
            float drain = 0f; // Суммарный расход.
            if (HasPower) // Пока есть заряд.
            {
                if (HeadlightsOn) drain += Mathf.Max(0f, headlightsDrainPerSecond); // Фары.
                if (InteriorLightsOn) drain += Mathf.Max(0f, interiorLightsDrainPerSecond); // Свет салона.
                if (stormLoad > 0.05f) drain += Mathf.Max(0f, sealingDrainPerSecond) * stormLoad; // Герметизация в бурю.
                if (Van != null && Van.RadarScreenOn) drain += Mathf.Max(0f, radarDrainPerSecond); // Ретро-экран радара/ночного видения (v0.24).
                chargePercent = Mathf.Clamp(chargePercent - drain * dt, 0f, 100f); // Списываем.
            }
            LastDrainPerSecond = drain; // Для тестов/отладки.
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
                string text = q == VehicleQuirk.InteriorFlicker ? "Сбой электроники: мерцает свет в салоне" : (q == VehicleQuirk.ShutterOpen ? "Сбой электроники: приоткрылась бронешторка окна" : "Сбой электроники: упала мощность фар");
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

        // Зарядка от лунного кристалла (E у энергоприёмника). Возвращает true, если кристалл потрачен и заряд вырос.
        public bool TryChargeFromCrystal(Inventory inventory, out float added)
        {
            added = 0f; // Прирост.
            if (inventory == null) return false; // Нет инвентаря.
            if (chargePercent >= 99.9f) return false; // Батарея уже полна.
            if (inventory.Count("crystal") <= 0 || !inventory.Remove("crystal", 1)) return false; // Нужен собранный на планете кристалл.
            float before = chargePercent; // До.
            chargePercent = Mathf.Min(100f, chargePercent + Mathf.Max(1f, crystalChargePercent)); // Заряжаем.
            added = chargePercent - before; // Прирост.
            GeneratorGlow = 1f; // Яркая подсветка приёмника.
            OnCrystalCharged?.Invoke(); // Событие (звук/эффект в VanRig).
            if (Van != null) Sfx.PlaySpatial(SfxId.GeneratorCharge, Van.transform.TransformPoint(Van.GeneratorLocalAnchor), 0.85f, 1f, 1.5f, 22f, Van.transform); // Звук энергетической подпитки (SFX, 3D).
            return true; // Успех.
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
            public float generatorGlow; // Подсветка приёмника.
        }

        // Снимок состояния для хоста/сети/сохранения.
        public PowerNetworkState CaptureState()
        {
            return new PowerNetworkState { chargePercent = chargePercent, headlightsOn = HeadlightsOn, interiorLightsOn = InteriorLightsOn, activeQuirk = (int)ActiveQuirk, quirkTimeLeft = QuirkTimeLeft, generatorGlow = GeneratorGlow }; // Снимок.
        }

        // Применяет состояние от хоста/из сохранения (без запуска звуков и событий сбоя).
        public void ApplyState(PowerNetworkState s)
        {
            chargePercent = Mathf.Clamp(s.chargePercent, 0f, 100f); // Заряд.
            HeadlightsOn = s.headlightsOn; InteriorLightsOn = s.interiorLightsOn; // Тумблеры.
            ActiveQuirk = (VehicleQuirk)Mathf.Clamp(s.activeQuirk, 0, 3); // Сбой.
            QuirkTimeLeft = ActiveQuirk == VehicleQuirk.None ? 0f : Mathf.Max(0f, s.quirkTimeLeft); // Таймер.
            GeneratorGlow = Mathf.Clamp01(s.generatorGlow); // Подсветка.
        }
    }
}
