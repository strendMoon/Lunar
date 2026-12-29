using System; // Action, события.
using UnityEngine; // Mathf, Time.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Причина урона/гибели игрока.</summary>
    public enum DamageCause
    {
        None = 0, // Нет причины.
        Suffocation = 1, // Нехватка кислорода (пустой баллон / нет баллона).
        Vacuum = 2, // Устаревшая причина (v1.20: шлем всегда надет; вне кабины действует только нехватка кислорода).
        Radiation = 3, // Сильная радиация (буря снаружи или в салоне с открытыми шторками без фильтра).
        Fall = 4, // v1.15: падение с высоты / в пропасть (окончательная гибель).
        ToxicOcean = 5 // v1.15: падение в токсичный океан/внешнюю зону (окончательная гибель; задел для водных карт).
    }

    /// <summary>
    /// Система здоровья и выживания игрока: кислород, радиация вокруг/в кабине, фильтр от радиации,
    /// безопасная зона броневика с регенерацией, периодический радиационный урон, удушье/вакуум и событие гибели.
    /// Работает с полями PlayerRig (_hp, _oxygen, _filterHost, _filterCharge) и обновляет HUD через GameUI.
    /// v1.20: шлем всегда надет — защита снаружи зависит только от запаса кислорода в баллоне и герметичной кабины.
    /// </summary>
    public class HealthSystem
    {
        // --- Пороговые значения и скорости (публичные, чтобы их можно было видеть в тестах/документации) ---
        public const float MaxHp = 100f; // Максимум здоровья.
        public const float CriticalRadiationThreshold = 0.25f; // Критический порог RAD (25%): выше — периодический урон.
        public const float RadiationTickInterval = 1.0f; // Период радиационного урона, сек.
        // v0.47: баланс кислорода — полного базового баллона (100%) хватает ровно на 8 минут (480 с) обычной ходьбы/стояния вне герметичной кабины.
        public const float O2FullTankSeconds = 480f; // Время расхода полного баллона 100% → 0% при базовой скорости, сек (8 минут).
        public const float O2DrainPerSecond = 100f / O2FullTankSeconds; // Базовая скорость траты: 0.208333 %/с (100f / 480f единиц в секунду).
        public const float O2SprintMultiplier = 1.25f; // Бег на Shift: расход ×1.25 (480 / 1.25 = 384 с ≈ 6.4 мин непрерывного спринта).
        public const float O2ImprovedTankFactor = 0.75f; // Улучшенный баллон oxygen_tank: расход ×0.75 (как раньше экономичнее базового на 25%, ~10.7 мин).
        public const float O2DrainPerSecondSprint = O2DrainPerSecond * O2SprintMultiplier; // Расход при беге: ~0.260417 %/с.
        public const float O2DrainPerSecondImproved = O2DrainPerSecond * O2ImprovedTankFactor; // Расход с улучшенным баллоном при ходьбе: ~0.15625 %/с.
        public const float SuffocationDamagePerSecond = 6f; // Урон при пустом баллоне/без баллона, HP/с.
        public const float VacuumDamagePerSecond = 4f; // Урон от вакуума без шлема или без куртки, HP/с.
        public const float RegenPerSecond = 1.5f; // Медленная регенерация в безопасной зоне, HP/с.
        public const float OutdoorRadiationFactor = 0.55f; // Радиация на улице во время бури (доля от интенсивности).
        public const float FilterDrainPerSecond = 10f; // Расход ресурса фильтра при 100% радиации, %/с.
        public const float LowHpThreshold = 0.25f; // Порог пульсации HUD (25% здоровья).

        readonly PlayerRig _player; // Владелец (игрок).
        float _radSmooth; // Сглаженный уровень радиации для HUD (быстро растёт, плавно спадает в безопасной зоне).
        float _radTickTimer; // Таймер периодического радиационного урона.
        float _suffTickTimer; // Таймер тиков удушья (визуал/звук/события).
        float _timeSinceDamage; // Время с последнего урона (для тестов/HUD).
        bool _prevSafe; // Были ли в безопасной зоне в прошлом кадре.

        // --- Публичное состояние (для HUD, PlayerRig и тестов) ---
        public float RadiationLevel { get; private set; } // 0..1 — уровень радиации для шкалы RAD (сглаженный).
        public float RadiationRaw { get; private set; } // 0..1 — мгновенная радиация вокруг/в кабине (до фильтра).
        public bool RadiationHazard { get; private set; } // Радиация выше критического порога и наносит урон.
        public bool FilterWorking { get; private set; } // Фильтр активирован и защищает (нейтрализует радиацию).
        public bool InSafeZone { get; private set; } // Игрок в безопасной зоне (герметичная кабина и т.п.).
        public bool Suffocating { get; private set; } // Идёт урон от удушья/вакуума.
        public bool VacuumExposed { get; private set; } // Нет шлема/куртки вне герметичной кабины.
        public bool DrainingOxygen { get; private set; } // Кислород расходуется из баллона.
        public bool SprintOxygenDrain { get; private set; } // v0.47: расход идёт в режиме бега (множитель ×1.25).
        public float CurrentO2DrainPerSecond { get; private set; } // v0.47: текущая скорость расхода кислорода, %/с (0, если баллон не расходуется).
        public bool HasBackpack { get; private set; } // Надет рюкзак с баллоном.
        public bool HasJacket { get; private set; } // Надета куртка скафандра.
        public bool InVan { get; private set; } // Игрок внутри броневика.
        public bool DoorClosed { get; private set; } // Боковая дверь закрыта.
        public bool StormLeak { get; private set; } // Разгерметизация из-за открытых шторок в бурю.
        public float DamageFlash { get; private set; } // 0..1 — импульс вспышки урона (затухает).
        public float SuffocationPulse { get; private set; } // 0..1 — пульс удушья для виньетки.
        public float TimeSinceDamage => _timeSinceDamage; // Секунд с последнего урона.
        public DamageCause LastDamageCause { get; private set; } // Последняя причина урона.
        public float LastDamageAmount { get; private set; } // Последний нанесённый урон.
        public int SuffocationTicks { get; private set; } // Сколько раз сработал тик удушья/вакуума (звук/событие).
        public int RadiationTicks { get; private set; } // Сколько раз сработал периодический радиационный урон.
        public int DeathCount { get; private set; } // Сколько раз игрок погиб.
        public DamageCause LastDeathCause { get; private set; } // Причина последней гибели.
        public bool Dead => _player != null && _player.IsDead; // v1.15: гибель окончательна в рамках текущего забега (респавна нет).

        // --- События ---
        public event Action<DamageCause, float> OnDamaged; // Нанесён урон (причина, количество).
        public event Action<DamageCause> OnDied; // Здоровье упало до 0 (событие гибели).
        public event Action OnEnteredSafeZone; // Вход в безопасную зону.
        public event Action OnLeftSafeZone; // Выход из безопасной зоны.

        public HealthSystem(PlayerRig player)
        {
            _player = player; // Запоминаем игрока.
            LastDamageCause = DamageCause.None; // По умолчанию причины нет.
        }

        // Сбрасывает накопленное состояние (новый спавн, загрузка, респаун).
        public void ResetState()
        {
            _radSmooth = 0f; RadiationLevel = 0f; RadiationRaw = 0f; _radTickTimer = 0f; _suffTickTimer = 0f; // Таймеры и радиация.
            RadiationHazard = false; FilterWorking = false; InSafeZone = false; _prevSafe = false; Suffocating = false; VacuumExposed = false; DrainingOxygen = false; // Флаги.
            SprintOxygenDrain = false; CurrentO2DrainPerSecond = 0f; // v0.47: сброс режима расхода кислорода.
            DamageFlash = 0f; SuffocationPulse = 0f; _timeSinceDamage = 100f; // Эффекты.
            StormLeak = false; // Разгерметизация.
        }

        // Восстанавливает сохранённый уровень радиации (v0.19), чтобы HUD и состояние совпадали после загрузки.
        public void RestoreRadiation(float level01)
        {
            _radSmooth = Mathf.Clamp01(level01); RadiationLevel = _radSmooth; RadiationRaw = _radSmooth; // Восстанавливаем сглаженный и мгновенный уровень.
        }

        // Сброс после нового спавна/загрузки (история смертей и счётчики сохраняются). В текущем забеге респавн после гибели отключён.
        public void NotifyRespawn()
        {
            ResetState(); // Полный сброс текущего состояния.
            LastDamageCause = DamageCause.None; // После возрождения причина урона не активна.
        }

        // v1.15: прямой урон (например, падение с высоты). При HP ≤ 0 запускает окончательную гибель.
        public void ApplyDirectDamage(DamageCause cause, float amount)
        {
            if (_player == null || _player.IsDead || amount <= 0f) return; // Уже мёртв/нет урона.
            _player._hp = Mathf.Clamp(_player._hp - amount, 0f, MaxHp); // Списываем HP.
            RegisterDamage(cause, amount); // Вспышка/причина/событие.
            if (_player._hp <= 0f) { TriggerDeath(cause); return; } // Финальная гибель (v1.52: OnHealthDepleted переводит тело в ragdoll и включает DeathSystem).
            if (cause == DamageCause.Fall) _player.NotifyFallDamage(amount); // v1.46: несмертельный урон от падения — комедийный ragdoll.
        }

        // v1.72: урон от падения по высоте (вызывается из PlayerRig.ApplyFallImpactLocal / серверного RPC):
        // fatal=true — смерть (HP=0, IsDead=true, смертельный ragdoll); иначе снимаем damage HP, при HP>0 и triggerRagdoll — временный Fall-ragdoll (вставание на Пробел через 2.0 с).
        public void ApplyFallImpact(int damage, bool triggerRagdoll, bool fatal)
        {
            if (_player == null || _player.IsDead) return; // Уже мёртв.
            if (fatal) { ApplyFatal(DamageCause.Fall); return; } // Выше 15 м — смерть.
            int dmg = Mathf.Clamp(damage, 0, 100); // Урон 0..100.
            if (dmg > 0) { _player._hp = Mathf.Clamp(_player._hp - dmg, 0f, MaxHp); RegisterDamage(DamageCause.Fall, dmg); } // Снимаем HP.
            if (_player._hp <= 0f) { TriggerDeath(DamageCause.Fall); return; } // HP кончилось — смерть.
            if (triggerRagdoll) _player.NotifyFallDamage(dmg); // Временный ragdoll (RagdollTrigger.Fall), подъём на Пробел через 2.0 с.
        }

        // v1.15: мгновенная окончательная гибель (падение ниже killY, токсичный океан, скриптовые события).
        public void ApplyFatal(DamageCause cause)
        {
            if (_player == null || _player.IsDead) return; // Повторно не убиваем.
            _player._hp = 0f; LastDamageCause = cause; RegisterDamage(cause, 100f); // HP = 0, причина/вспышка.
            TriggerDeath(cause); // Финальная гибель.
        }

        // Единая точка фиксации смерти: счётчик, событие, окончательная блокировка PlayerRig (без возрождения на чекпоинте).
        void TriggerDeath(DamageCause cause)
        {
            if (_player == null || _player.IsDead) return; // Защита от двойного вызова.
            LastDeathCause = cause; DeathCount++; // Причина и счётчик.
            OnDied?.Invoke(cause); // Событие для внешних систем/тестов.
            _player.OnHealthDepleted(cause); // PlayerRig помечает IsDead, отключает управление и запускает DeathSystem (экран поражения/наблюдатель).
        }

        // Регистрирует факт урона: вспышка, причина, событие.
        void RegisterDamage(DamageCause cause, float amount)
        {
            LastDamageCause = cause; LastDamageAmount = amount; _timeSinceDamage = 0f; // Запоминаем.
            DamageFlash = Mathf.Clamp01(DamageFlash + Mathf.Clamp(amount / 12f, 0.2f, 0.8f)); // Импульс для виньетки/вспышки.
            OnDamaged?.Invoke(cause, amount); // Внешние подписчики.
        }

        // Главный тик системы (вызывается из PlayerRig.UpdateHealthAndStatus каждый кадр).
        public void Tick(float dt)
        {
            if (_player == null || _player.UI == null || _player.World == null || _player.World.Planet == null) return; // Мир не готов.
            if (dt <= 0f) return; // Пауза/нулевой шаг.
            GameUI ui = _player.UI; WorldBootstrap world = _player.World; VanRig van = _player.Van; Inventory inv = _player.Inventory; // Ссылки.
            bool inVan = _player.Mode == PlayerMode.InVan || _player.Mode == PlayerMode.Driving; // Внутри броневика.
            bool doorClosed = van != null && van.SideDoorClosed; // Дверь закрыта.
            int totalWindows = van != null ? van.WindowCount : 0; // Всего бронеокон.
            int openWindows = van != null ? van.OpenWindowCount : 0; // Открытых шторок.
            bool stormActive = world.StormActive; // Идёт ли буря.
            float stormIntensity = world.StormIntensity; // Интенсивность бури 0..1.
            bool hasJacket = true; // v1.38: скафандр — неотъемлемая часть модели (как шлем), всегда защищает от радиации.
            bool hasBackpack = inv != null && EquipmentRules.IsBackpack(inv.EquippedId((int)EquipmentSlot.Backpack)); // Рюкзак с баллоном.
            InVan = inVan; DoorClosed = doorClosed; HasJacket = hasJacket; HasBackpack = hasBackpack; // Состояние для HUD/тестов (шлем всегда надет).

            // --- 1. Радиация вокруг/в кабине ---
            // В салоне: доля открытых шторок × интенсивность + утечка при полностью разряженной батарее (защита салона перестаёт работать).
            float radInside = inVan && van != null ? Mathf.Clamp01(stormIntensity * (van.WindowRadiationFraction + van.CabinPowerLeak)) : 0f; // Шторки + отказ энергозащиты при 0% заряда.
            if (inVan && !stormActive && stormIntensity <= 0.001f) radInside = 0f; // В спокойную погоду радиации в салоне нет даже с открытыми шторками.
            float radOutside = !inVan ? Mathf.Clamp01(stormIntensity * OutdoorRadiationFactor) : 0f; // На улице во время бури.
            float radRaw = inVan ? radInside : radOutside; // Мгновенная радиация вокруг игрока.
            // Безопасная зона: в кабине, дверь закрыта, и либо все шторки закрыты, либо погода спокойная.
            bool allClosed = openWindows == 0; // Все бронешторки закрыты.
            bool calmWeather = !stormActive && stormIntensity <= 0.001f; // Спокойная погода (нет активной бури и остаточной радиации).
            bool safe = inVan && doorClosed && (allClosed || calmWeather); // Герметичная кабина.
            // Сглаженный RAD для HUD: быстро растёт при опасности и постепенно спадает в безопасной зоне.
            float radDelta = radRaw > _radSmooth ? 0.9f : 0.18f; // Быстрый рост при опасности и медленное спадание, ед/с.
            _radSmooth = Mathf.MoveTowards(_radSmooth, safe ? 0f : radRaw, dt * radDelta); // В безопасной зоне цель 0 (постепенно спадает).
            RadiationRaw = radRaw; RadiationLevel = Mathf.Clamp01(_radSmooth); // Сохраняем.
            if (safe) _radSmooth = Mathf.MoveTowards(_radSmooth, 0f, dt * 0.06f); // В безопасной зоне — гарантированное плавное затухание до нуля.

            // --- 2. Фильтр от радиации: нейтрализует радиацию, расходуя ресурс ---
            bool filterWorks = _player._filterHost != 0 && _player._filterCharge > 0f; // Активен ли фильтр.
            FilterWorking = filterWorks; // Для HUD.
            float radEffective = radRaw; // Радиация, которая реально воздействует на игрока.
            if (filterWorks) // Фильтр работает.
            {
                if (radRaw > 0.001f) // Радиация есть — фильтр расходует ресурс.
                {
                    radEffective = 0f; // Полностью нейтрализуем урон.
                    _player._filterCharge = Mathf.Max(0f, _player._filterCharge - FilterDrainPerSecond * radRaw * dt); // Расход ресурса.
                    if (_player._filterCharge <= 0f) // Ресурс исчерпан.
                    {
                        _player._filterHost = 0; _player._filterCharge = 0f; // Отключаем фильтр.
                        ui.Toast("Фильтр от радиации выработал ресурс — вставьте или активируйте новый фильтр", 5f); // Сообщение.
                        _player.RefreshEquipmentUI(); // Обновляем слоты/шкалу.
                        filterWorks = false; FilterWorking = false; // Фильтра больше нет.
                        radEffective = radRaw; // Радиация снова действует.
                    }
                }
                else radEffective = 0f; // Радиации нет — фильтр защищает, ресурс не тратится.
            }

            // --- 3. Кислород: расходуется вне герметичной кабины (снаружи или при разгерметизации); шлем всегда надет ---
            bool stormLeak = stormActive && openWindows > 0; // Открытые шторки в бурю разгерметизируют кабину.
            StormLeak = stormLeak; // Для HUD/тестов.
            bool cabinSealedForO2 = inVan && doorClosed && !stormLeak; // Кабина герметична для дыхания.
            bool draining = !cabinSealedForO2; // v1.20: на улице/при разгерметизации кислород расходуется всегда (шлем — часть скафандра).
            DrainingOxygen = draining; // Для HUD.
            SprintOxygenDrain = false; CurrentO2DrainPerSecond = 0f; // v0.47: по умолчанию расхода нет (герметичная кабина).
            if (draining) // Дышим из баллона.
            {
                if (hasBackpack && _player._oxygen > 0f) // Баллон надет и не пуст.
                {
                    bool improved = inv != null && inv.EquippedId((int)EquipmentSlot.Backpack) == "oxygen_tank"; // Улучшенный баллон.
                    bool sprinting = _player.IsSprinting; // v0.47: реальный бег на Shift (движение > 4.4 м/с на земле вне фургона); стоя/шаг — базовая скорость.
                    float rate = sprinting ? O2DrainPerSecondSprint : O2DrainPerSecond; // v0.47: 100/480 %/с в ходьбе/стоя, ×1.25 в беге (~6.4 мин).
                    if (improved) rate *= O2ImprovedTankFactor; // Экономичнее с улучшенным баллоном (×0.75).
                    SprintOxygenDrain = sprinting; CurrentO2DrainPerSecond = rate; // Текущий режим расхода (для HUD/тестов/лога).
                    _player._oxygen = Mathf.Max(0f, _player._oxygen - rate * dt); // Расход.
                }
            }
            bool noO2 = draining && (!hasBackpack || _player._oxygen <= 0f); // Кислорода нет (пустой баллон или его нет).
            bool vacuum = false; // v1.20: проверка «снятого шлема» удалена — шлем всегда надет, вне кабины защищает только кислород баллона.

            // --- 4. Урон от удушья при нехватке кислорода: плавно каждый кадр с визуальным/звуковым эффектом ---
            float suffDps = 0f; // Суммарный урон в секунду.
            if (noO2) suffDps += SuffocationDamagePerSecond; // Пустой баллон / нет баллона вне герметичной кабины.
            Suffocating = noO2; VacuumExposed = false; // Флаги для HUD/тестов.
            if (suffDps > 0f) // Удушье/вакуум.
            {
                _player._hp = Mathf.Max(0f, _player._hp - suffDps * dt); // Плавное уменьшение здоровья каждую секунду.
                _timeSinceDamage = 0f; LastDamageCause = noO2 ? DamageCause.Suffocation : DamageCause.Vacuum; // Причина.
                _suffTickTimer += dt; // Тик визуала/звука.
                if (_suffTickTimer >= 0.9f) // Раз в ~0.9 с — звук удушья и событие урона.
                {
                    _suffTickTimer -= 0.9f; SuffocationTicks++; // Счётчики.
                    RegisterDamage(LastDamageCause, suffDps * 0.9f); // Вспышка/событие.
                    _player.PlaySuffocationCue(noO2); // Процедурный звук удушья.
                }
            }
            else _suffTickTimer = 0f; // Нет удушья — таймер сброшен.

            // --- 5. Периодический урон от сильной радиации (критический порог 25% и выше) ---
            bool radHazard = radEffective > CriticalRadiationThreshold - 0.0005f; // 25% и выше (напр. 2 открытые шторки из 8 дают ровно 0.25) — радиация опасна.
            RadiationHazard = radHazard; // Для HUD/тестов.
            if (radHazard) // Радиация опасна.
            {
                _radTickTimer += dt; // Копим время до следующего тика.
                if (_radTickTimer >= RadiationTickInterval) // Раз в секунду — периодический урон.
                {
                    _radTickTimer -= RadiationTickInterval; // Оставляем остаток.
                    float dmg = 7f * (hasJacket ? 1f : 1.35f) * radEffective; // v1.20: шлем всегда надет — урон зависит только от куртки и уровня RAD.
                    _player._hp = Mathf.Max(0f, _player._hp - dmg); // Наносим урон.
                    RadiationTicks++; // Счётчик.
                    RegisterDamage(DamageCause.Radiation, dmg); // Вспышка/событие.
                    _player.PlayRadiationTick(); // v1.40: мягкий атмосферный звук урона от бури.
                }
            }
            else _radTickTimer = 0f; // Ниже порога/фильтр защищает — таймер сброшен.

            // --- 6. Безопасная зона: урон прекращён, здоровье медленно регенерирует, RAD спадает ---
            if (safe) // Герметичная кабина.
            {
                if (_player._hp > 0f && _player._hp < MaxHp) _player._hp = Mathf.Min(MaxHp, _player._hp + RegenPerSecond * dt); // Медленная регенерация.
                _radTickTimer = 0f; _suffTickTimer = 0f; // Никакого периодического урона.
            }
            _player._hp = Mathf.Clamp(_player._hp, 0f, MaxHp); // HP всегда в [0..100].

            // --- 7. Эффекты и переходы безопасной зоны ---
            DamageFlash = Mathf.Max(0f, DamageFlash - dt * 2.2f); // Вспышка урона затухает.
            SuffocationPulse = Suffocating ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 7f) : 0f; // Пульс удушья.
            _timeSinceDamage += dt; // Время с последнего урона.
            if (_prevSafe != safe) // Смена режима безопасной зоны.
            {
                _prevSafe = safe; // Запоминаем.
                if (safe) OnEnteredSafeZone?.Invoke(); else OnLeftSafeZone?.Invoke(); // События.
            }
            InSafeZone = safe; // Для HUD/тестов.

            // --- 8. Обновление HUD ---
            ui.SetHealth(_player._hp); // Шкала HP (пульсация <25% и виньетка — в GameUI.Update).
            ui.SetStatus(_player._hp, true, inVan, doorClosed, hasJacket); // Строка статуса/предупреждения (шлем всегда надет).
            ui.SetOxygen(_player.OxygenPercent, hasBackpack, draining, filterWorks, _player._filterCharge); // Полоса O₂.
            ui.SetRadiation(RadiationLevel, radHazard, filterWorks, _player._filterCharge, _player._filterHost, CriticalRadiationThreshold); // Шкала RAD + фильтр.
            ui.SetHudEffects(DamageFlash, Suffocating ? 1f : 0f, noO2); // Виньетка/вспышка/удушье.
            // Подробная строка бури/радиации в салоне (существующая панель) — обновляем и её.
            ui.SetStormStatus(stormActive, stormIntensity, openWindows, totalWindows, radInside, inVan, filterWorks, _player._filterCharge);

            // --- 9. Гибель при HP = 0 (v1.15: окончательная, без респавна на чекпоинте) ---
            if (_player._hp <= 0f && !_player.IsDead) // Здоровье кончилось.
            {
                DamageCause cause = LastDamageCause != DamageCause.None ? LastDamageCause : DamageCause.Suffocation; // Причина гибели.
                TriggerDeath(cause); // Счётчик, событие и окончательная гибель (экран поражения или орбитальный наблюдатель).
            }
        }
    }
}
