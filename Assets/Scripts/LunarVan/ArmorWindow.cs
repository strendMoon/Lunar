using UnityEngine; // MonoBehaviour, Transform, BoxCollider, Renderer, Material.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Интерактивное бронированное окно: стекло + индивидуальная подвижная бронешторка со своим состоянием (открыто/закрыто).
    /// Открывается/закрывается только по взаимодействию с этим конкретным окном (Raycast + E в PlayerRig).
    /// Открытая шторка пропускает радиацию бури в салон; закрытая — полностью блокирует. Радиация в салоне пропорциональна доле открытых окон.
    /// </summary>
    public class ArmorWindow : MonoBehaviour
    {
        public VanRig Van; // Ссылка на фургон (для статистики радиации).
        public int Index; // Порядковый номер окна (для отладки/тестов).
        public bool IsOpen { get; private set; } // Собственное состояние конкретного окна: false — броня закрыта, true — шторка поднята.
        public float OpenAmount => _anim; // Текущая степень открытия 0..1 (для анимации/тестов).
        public Transform Shutter; // Подвижная бронешторка (двигается вверх при открытии).
        public Vector3 ShutterClosedLocal; // Локальная позиция шторки в закрытом состоянии.
        public Vector3 ShutterOpenLocal; // Локальная позиция шторки в открытом состоянии.
        public Vector3 ShutterOpenScale = Vector3.one; // v0.49: масштаб шторки в открытом состоянии (для дверной шторки — складывается в короб).
        public Vector3 AimPoint => transform.position; // Точка прицеливания/центр окна в мировых координатах.
        public Renderer Lamp; // Индикатор состояния на корпусе (красный — закрыто, зелёный — открыто).
        public Material LampClosed; // Материал индикатора «закрыто».
        public Material LampOpen; // Материал индикатора «открыто».
        float _anim; // 0 — шторка полностью опущена (закрыта), 1 — полностью поднята (открыта).

        // Инициализация после сборки геометрии: запоминаем позиции шторки и начальное состояние (закрыто).
        public void Init(VanRig van, int index, Transform shutter, Vector3 closedLocal, Vector3 openLocal)
        {
            Van = van; Index = index; Shutter = shutter; ShutterClosedLocal = closedLocal; ShutterOpenLocal = openLocal; // Ссылки и координаты.
            IsOpen = false; _anim = 0f; // По умолчанию все шторки закрыты бронёй.
            if (Shutter != null) { Shutter.localPosition = ShutterClosedLocal; Shutter.localScale = Vector3.one; } // Ставим шторку в закрытое положение.
            RefreshLamp(); // Красный индикатор.
        }

        // Переключает состояние этого окна (вызывается PlayerRig по E при наведении на окно).
        // v1.42: в кооперативе запрос уходит на сервер (VanRig.ToggleArmorWindow → ServerRpc → NetworkVariable<bool>).
        public void Toggle()
        {
            if (Van != null) { Van.ToggleArmorWindow(Index); return; } // Через владельца (соло — локально, кооп — серверная NetworkVariable).
            SetOpen(!IsOpen, true); // Без владельца — прямое переключение.
        }

        // Принудительно задаёт состояние (для загрузки/сети/тестов); анимация плавно догонит цель.
        public void SetOpen(bool open, bool playSound = true)
        {
            bool changed = IsOpen != open; // Изменилось ли состояние.
            IsOpen = open; // Состояние.
            RefreshLamp(); // Индикатор.
            if (!open) _anim = Mathf.Min(_anim, 1f); // При закрытии просто анимируем вниз.
            if (changed && playSound) Sfx.PlaySpatial(SfxId.Shutter, transform.position, 0.65f, open ? 1.03f : 0.96f, 1.5f, 24f); // Звук бронешторки (3D, SFX).
        }

        // v1.42: мгновенный сброс шторки в базовое положение (новая экспедиция/перезапуск без анимации).
        public void ResetImmediate(bool open)
        {
            IsOpen = open; _anim = open ? 1f : 0f; // Мгновенно.
            if (Shutter != null)
            {
                Shutter.localPosition = Vector3.Lerp(ShutterClosedLocal, ShutterOpenLocal, _anim); // Позиция.
                Shutter.localScale = Vector3.Lerp(Vector3.one, ShutterOpenScale, _anim); // Масштаб (дверная шторка).
            }
            RefreshLamp(); // Индикатор.
        }

        // Обновляет цвет индикатора на корпусе окна.
        public void RefreshLamp()
        {
            if (Lamp == null) return; // Нет индикатора.
            Material m = IsOpen ? LampOpen : LampClosed; // Зелёный/бирюзовый при открытом обзоре, красный при броне.
            if (m != null) Lamp.sharedMaterial = m; // Меняем материал.
        }

        // Плавная анимация сдвига бронешторки вверх/вниз (независимо для каждого окна).
        void Update()
        {
            if (Shutter == null) return; // Нет шторки.
            float target = IsOpen ? 1f : 0f; // Куда стремимся.
            if (!Mathf.Approximately(_anim, target)) // Если ещё не в целевом положении.
            {
                _anim = Mathf.MoveTowards(_anim, target, Time.deltaTime * 2.4f); // Скорость хода шторки.
                float k = _anim * _anim * (3f - 2f * _anim); // Плавное ускорение/замедление.
                Shutter.localPosition = Vector3.Lerp(ShutterClosedLocal, ShutterOpenLocal, k); // Сдвигаем только эту шторку.
                Shutter.localScale = Vector3.Lerp(Vector3.one, ShutterOpenScale, k); // v0.49: дверная шторка при подъёме складывается в короб (для боковых — Vector3.one).
            }
        }
    }
}
