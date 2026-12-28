using UnityEngine; // MonoBehaviour, Collider, BoxCollider, Renderer, Material, Transform.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Идентификатор механической кнопки/тумблера на приборной панели и центральной консоли (v0.21).</summary>
    public enum CockpitButtonId
    {
        Headlights = 0, // Внешние фары (тумблер на наклонённой приборке).
        InteriorLights = 1, // Свет в салоне (тумблер на наклонённой приборке).
        SideDoor = 2, // Боковая дверь и телескопический трап.
        EmergencySeal = 3, // Красная кнопка аварийной герметизации (закрыть все бронешторки).
        ResetElectronics = 4, // Сброс электроники / перезапуск.
        Boost = 5, // Форсаж / импульс тяги (расходует заряд батареи).
        Horn = 6, // Звуковой сигнал (клаксон).
        RadarPower = 7, // Питание ретро-экрана «Радар / Ночное видение» на приборке (v0.24).
        // v0.87: потолочная панель бронешторок (10 кнопок: 6 боковых окон, лобовое, дверь и 2 мастер-кнопки).
        OpenAllShutters = 8, // Мастер-кнопка «Открыть все» (все боковые, лобовые и дверная шторка).
        ArmorWindow1 = 9, // Боковая бронешторка №1 (ArmorWindows[0]).
        ArmorWindow2 = 10, // Боковая бронешторка №2 (ArmorWindows[1]).
        ArmorWindow3 = 11, // Боковая бронешторка №3 (ArmorWindows[2]).
        ArmorWindow4 = 12, // Боковая бронешторка №4 (ArmorWindows[3]).
        ArmorWindow5 = 13, // Боковая бронешторка №5 (ArmorWindows[4]).
        ArmorWindow6 = 14, // Боковая бронешторка №6 (ArmorWindows[5]).
        FrontShutter = 15, // Лобовые бронешторки (FrontArmorShutter).
        DoorShutter = 16, // Бронешторка окна входной двери (DoorArmorWindow).
        // Псевдонимы для читаемости/совместимости.
        CloseAllShutters = EmergencySeal, // «Задраить все» — та же аварийная герметизация.
        OpenAllWindows = OpenAllShutters,
        Shutter1 = ArmorWindow1, Shutter2 = ArmorWindow2, Shutter3 = ArmorWindow3,
        Shutter4 = ArmorWindow4, Shutter5 = ArmorWindow5, Shutter6 = ArmorWindow6
    }

    /// <summary>Тип механического отклика: кнопка прожимается внутрь или рычажок тумблера перещёлкивается.</summary>
    public enum CockpitButtonMode
    {
        PushButton = 0, // Плавное смещение внутрь панели по локальной оси с возвратом.
        ToggleLever = 1 // Поворот рычажка тумблера вкл/выкл.
    }

    /// <summary>
    /// Универсальный скрипт физической кнопки/тумблера на приборной панели броневика (v0.21).
    /// Имеет собственный коллайдер (слой Cockpit или Interactable для существующих тумблеров), физически прожимается
    /// по локальной оси/перещёлкивает рычажок, меняет светодиод, проигрывает клик через SFX и синхронизирует
    /// счётчик нажатий (анимацию) по сети через VehicleNetworkState.
    /// </summary>
    public class CockpitInteractiveButton : MonoBehaviour
    {
        public VanRig Van; // Броневик-владелец.
        public CockpitButtonId Id; // Функция кнопки.
        public CockpitButtonMode Mode = CockpitButtonMode.PushButton; // Тип механического отклика.
        public string HintText = "[ЛКМ] Кнопка"; // Подсказка при наведении (например, «[ЛКМ] Внешние фары»).
        public string Label = ""; // Короткая подпись на панели (для тестов/отладки).
        public Transform PressPart; // Подвижная часть кнопки (для PushButton).
        public Vector3 PressLocalDelta = new Vector3(0f, 0f, 0.004f); // v1.37: безопасный ход вдавливания (раньше 0.014/0.008 — колпачок входил в плоскость кольца/безеля и давал z-fighting/лишние полигоны).
        public float PressHoldSeconds = 0.07f; // Сколько держим кнопку в нажатом состоянии.
        public float PressReturnSeconds = 0.14f; // Время плавного возврата.
        public Renderer LedRenderer; // Рендерер светодиода рядом с кнопкой.
        public Material LedOnMat; // Материал «включено/активно».
        public Material LedOffMat; // Материал «выключено/неактивно».
        public VanInteriorInteractable LinkedInteractable; // Для существующих тумблеров с E-взаимодействием (рычажок/LED ведёт VanInteriorInteractable).
        public Collider Collider { get; private set; } // Собственный коллайдер кнопки.

        // --- Публичное состояние (для UI, сети и тестов) ---
        public int PressCount { get; private set; } // Счётчик нажатий (синхронизируется по сети для анимации).
        public float Press01 { get; private set; } // Текущее вдавливание 0..1.
        public bool IsLedOn { get; private set; } // Текущее состояние светодиода.
        public bool IsPressedVisual => Press01 > 0.25f; // Кнопка визуально вдавлена.
        public Vector3 PressRestLocalPosition { get; private set; } // Исходная локальная позиция подвижной части.

        float _pressHold; // Остаток удержания в нажатом состоянии.
        float _pressTarget; // Целевое вдавливание.
        bool _hasRest; // Запомнили ли исходную позицию.

        // Настраивает кнопку при сборке панели (вызывается из VanRig).
        public void Configure(VanRig van, CockpitButtonId id, CockpitButtonMode mode, string hint, string label,
            Transform pressPart, Vector3 pressLocalDelta, Renderer led, Material ledOn, Material ledOff, VanInteriorInteractable linked = null)
        {
            Van = van; Id = id; Mode = mode; HintText = hint ?? ("[ЛКМ] " + id); Label = label ?? ""; // Основные поля.
            PressPart = pressPart; PressLocalDelta = pressLocalDelta; // Анимация вдавливания.
            LedRenderer = led; LedOnMat = ledOn; LedOffMat = ledOff; LinkedInteractable = linked; // Светодиод и связь с E-тумблером.
            if (LinkedInteractable != null && LedRenderer == null) LedRenderer = LinkedInteractable.Led; // Для существующих тумблеров берём их LED.
            if (PressPart != null) { PressRestLocalPosition = PressPart.localPosition; _hasRest = true; } // Запоминаем исходную позицию подвижной части.
            Collider = GetComponent<Collider>(); // Свой коллайдер (может быть уже добавлен сборщиком).
            // v0.68: запасной коллайдер тоже с выносом вперёд над панелью (-Z), чтобы прицел пешком/из кресла надёжно попадал в кнопку.
            if (Collider == null) { BoxCollider bc = gameObject.AddComponent<BoxCollider>(); bc.isTrigger = true; bc.center = new Vector3(0f, 0f, -0.032f); bc.size = new Vector3(0.14f, 0.14f, 0.10f); Collider = bc; } // Гарантируем коллайдер.
            ApplyPressVisual(); // Начальное положение.
        }

        // Нажатие ЛКМ/E (локальный игрок, сидя в кресле или стоя в салоне — без проверки isSeated): счётчик + анимация + функция через VanRig.
        public bool Press()
        {
            if (Van == null) return false; // Нет владельца.
            if (Van.DriverAtWheel) return false; // v1.37: за рулём кнопки торпедо/потолка полностью отключены.
            PressCount++; // Счётчик для сети.
            StartPressAnimation(); // Физический отклик (вдавливание/перещёлкивание).
            Van.ExecuteCockpitButton(this); // Выполняем действие кнопки (свет, дверь, герметизация, форсаж, гудок и т.д.).
            return true; // Нажата.
        }

        // Запускает анимацию прожимания (локально или при получении сетевого нажатия).
        public void StartPressAnimation()
        {
            if (Mode != CockpitButtonMode.PushButton || PressPart == null) return; // У тумблера рычажок ведёт состояние/Interactable.
            _pressHold = Mathf.Max(0.02f, PressHoldSeconds); // Держим вдавленной.
            _pressTarget = 1f; // Цель — внутрь.
        }

        // Сетевая синхронизация нажатия: при увеличении счётчика проигрываем анимацию и щелчок (видно/слышно пассажиру).
        public void ApplyNetworkState(int pressCount, bool playClick = true)
        {
            if (pressCount > PressCount) // На хосте/у другого игрока нажали кнопку.
            {
                PressCount = pressCount; // Принимаем счётчик.
                StartPressAnimation(); // Анимация прожимания/перещёлкивания.
                if (playClick && Van != null) Van.PlayCockpitClick(this, true); // Механический клик в 3D (SFX) у пассажира/клиента.
            }
            else PressCount = pressCount; // Синхронизируем точное значение (например, после загрузки/сброса).
        }

        // Обновляет светодиод кнопки.
        public void SetLed(bool on)
        {
            IsLedOn = on; // Запоминаем состояние.
            if (LedRenderer == null) return; // Нет светодиода.
            Material mat = on ? LedOnMat : LedOffMat; // Выбор материала.
            if (mat != null) LedRenderer.sharedMaterial = mat; // Применяем.
        }

        // Возвращает подсказку для текущего состояния (например, «[ЛКМ] Боковая дверь и трап»).
        public string GetHint() => string.IsNullOrEmpty(HintText) ? ("[ЛКМ] " + Id) : HintText; // Текст подсказки.

        void Update()
        {
            if (Mode != CockpitButtonMode.PushButton || PressPart == null) return; // Только кнопки с вдавливанием.
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (_pressHold > 0f) { _pressHold -= dt; _pressTarget = 1f; } else _pressTarget = 0f; // Держим, затем отпускаем.
            float speed = _pressTarget > Press01 ? 1f / Mathf.Max(0.015f, PressHoldSeconds * 0.65f) : 1f / Mathf.Max(0.03f, PressReturnSeconds); // Скорость вжатия/возврата.
            Press01 = Mathf.MoveTowards(Press01, _pressTarget, dt * speed); // Плавно.
            ApplyPressVisual(); // Смещаем подвижную часть по локальной оси.
        }

        void ApplyPressVisual()
        {
            if (PressPart == null || !_hasRest) return; // Нет подвижной части.
            // v1.37: ограничиваем ход вдавливания 6 мм — подвижная часть не пересекает плоскость кольца/безеля (без z-fighting и «лишних» полигонов).
            Vector3 delta = Vector3.ClampMagnitude(PressLocalDelta, 0.006f);
            PressPart.localPosition = PressRestLocalPosition + delta * Mathf.Clamp01(Press01); // Внутрь панели по локальной оси.
        }
    }
}
