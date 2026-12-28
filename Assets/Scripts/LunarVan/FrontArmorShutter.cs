using UnityEngine; // MonoBehaviour, Transform, Renderer, Material, Vector3, Mathf, Time.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Подвижные металлические бронешторки лобового стекла (v0.24): две створки в едином угловатом индустриальном стиле.
    /// По умолчанию закрыты; при открытии плавно уезжают вверх под козырёк/кожух крыши, при закрытии опускаются на стекло.
    /// Корень остаётся на месте (коллайдер слоя Window для наведения и E), движется дочерний контейнер Moving.
    /// Открытые лобовые шторки пропускают радиацию бури и нарушают герметичность кабины наравне с боковыми.
    /// </summary>
    public class FrontArmorShutter : MonoBehaviour
    {
        public VanRig Van; // Броневик-владелец.
        public Transform Moving; // Подвижный контейнер с двумя створками.
        public Vector3 ClosedLocal; // Локальная позиция створок в закрытом состоянии.
        public Vector3 OpenLocal; // Локальная позиция створок в открытом состоянии (под козырьком крыши).
        public Vector3 OpenScale = new Vector3(1f, 0.07f, 1f); // При подъёме створки подтягиваются/складываются в кожух крыши, не торча над крышей.
        public bool IsOpen { get; private set; } // Состояние: false — закрыты, true — подняты.
        public float OpenAmount => _anim; // Текущая степень открытия 0..1 (для анимации/тестов).
        public Vector3 AimPoint => transform.position; // Точка прицеливания (центр лобового стекла).
        public Renderer Lamp; // Индикатор на кожухе (опционально).
        public Material LampClosed; // Материал «закрыто».
        public Material LampOpen; // Материал «открыто».
        float _anim; // 0 — опущены (закрыто), 1 — подняты (открыто).

        // Инициализация после сборки геометрии: запоминаем позиции и начальное состояние (закрыто).
        public void Init(VanRig van, Transform moving, Vector3 closedLocal, Vector3 openLocal)
        {
            Van = van; Moving = moving; ClosedLocal = closedLocal; OpenLocal = openLocal; // Ссылки/координаты.
            IsOpen = false; _anim = 0f; // По умолчанию лобовые шторки закрыты.
            if (Moving != null) { Moving.localPosition = ClosedLocal; Moving.localScale = Vector3.one; } // Закрытое положение.
            RefreshLamp(); // Индикатор.
        }

        // Переключает лобовые шторки (E при наведении на лобовое стекло/шторки).
        // v1.42: в кооперативе — через серверную NetworkVariable<bool> (VanRig.ToggleFrontShutter).
        public void Toggle()
        {
            if (Van != null) { Van.ToggleFrontShutter(); return; } // Через владельца (соло — локально, кооп — сеть).
            SetOpen(!IsOpen, true, true); // Без владельца — прямое переключение.
        }

        // Принудительно задаёт состояние (сеть/загрузка/аварийная герметизация); анимация плавно догонит цель.
        public void SetOpen(bool open, bool playSound = true, bool force = false)
        {
            if (!force && Van != null && Van.DriverAtWheel && IsOpen != open) return; // v1.37: за рулём лобовая бронешторка не меняет положение.
            bool changed = IsOpen != open; // Изменилось ли состояние.
            IsOpen = open; // Новое состояние.
            RefreshLamp(); // Индикатор на кожухе.
            if (changed && playSound) Sfx.PlaySpatial(SfxId.FrontShutter, AimPoint, 0.86f, open ? 1.02f : 0.94f, 1.5f, 28f, Van != null ? Van.transform : null, 0.03f); // Тяжёлый металлический механизм в группе SFX.
            if (changed && Van != null) Van.OnFrontShutterChanged(); // Гермозамок/LED/кнопки обновляются сразу.
        }

        // Мгновенно ставит створки в положение (старт/телепорт/инициализация) без анимации.
        public void SetOpenImmediate(bool open)
        {
            IsOpen = open; _anim = open ? 1f : 0f; // Мгновенно.
            if (Moving != null) { Moving.localPosition = Vector3.Lerp(ClosedLocal, OpenLocal, _anim); Moving.localScale = Vector3.Lerp(Vector3.one, OpenScale, _anim); } // Позиция/масштаб.
            RefreshLamp(); // Индикатор.
        }

        public void RefreshLamp()
        {
            if (Lamp == null) return; // Нет индикатора.
            Material m = IsOpen ? LampOpen : LampClosed; // Материал по состоянию.
            if (m != null) Lamp.sharedMaterial = m; // Применяем.
        }

        // Плавная анимация подъёма/опускания створок (SmoothStep по прогрессу 0..1).
        void Update()
        {
            if (Moving == null) return; // Нет подвижной части.
            float target = IsOpen ? 1f : 0f; // Куда стремимся.
            if (!Mathf.Approximately(_anim, target)) // Ещё в движении.
            {
                _anim = Mathf.MoveTowards(_anim, target, Time.deltaTime * 1.55f); // Скорость хода тяжёлых створок.
                float k = _anim * _anim * (3f - 2f * _anim); // Плавное ускорение/замедление.
                Moving.localPosition = Vector3.Lerp(ClosedLocal, OpenLocal, k); // Сдвигаем створки вверх под козырёк.
                Moving.localScale = Vector3.Lerp(Vector3.one, OpenScale, k); // Створки подтягиваются/складываются в кожух крыши.
            }
        }
    }
}
