using UnityEngine; // Unity API: Rigidbody, Collider, Physics.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.46/v1.48: физический полёт выброшенного/брошенного предмета (Q или обычный выброс).
    /// Предмет — настоящий динамический Rigidbody с гравитацией (isKinematic=false, useGravity=true, WakeUp) и активными
    /// НЕ-триггер коллайдерами; скорость броска задаётся строго по направлению взгляда камеры (+ Vector3.up * 1.5).
    /// Компонент ведёт rec.Pos для подбора/сетевого снимка и удаляется после спокойного приземления (физика остаётся включённой).
    /// </summary>
    public class ThrownPickupFlight : MonoBehaviour
    {
        public const float Gravity = 9.81f; // Гравитация (использует Rigidbody.useGravity).
        public const float HitRadius = 0.68f; // Совместимость с v1.46 (попадание теперь ловит RagdollController по скорости Rigidbody).

        WorldBootstrap _world; // Мир.
        WorldPickup _rec; // Запись предмета.
        Rigidbody _rb; // Физическое тело предмета.
        float _age, _slowTime; // Время полёта и время «почти покоя» для фиксации приземления.
        bool _landed; // Предмет уже успокоился на поверхности.
        public bool Landed => _landed; // Приземлился/успокоился ли предмет.
        public Vector3 Velocity => _rb != null ? _rb.linearVelocity : Vector3.zero; // Текущая скорость (для тестов/урона).
        public WorldPickup Record => _rec; // Запись предмета.
        public Rigidbody Body => _rb; // Rigidbody предмета (для тестов).

        // Запуск физического полёта: принудительно включает динамику, гравитацию, коллайдеры и задаёт скорость.
        public void Begin(WorldBootstrap world, WorldPickup rec, Vector3 startPos, Vector3 velocity)
        {
            _world = world; _rec = rec; _age = 0f; _slowTime = 0f; _landed = false; // Состояние.
            transform.position = startPos; // Старт (на высоте руки при броске / чуть выше грунта при обычном выбросе).
            ForcePhysics(); // v1.48: принудительно включаем физику и все коллайдеры.
            if (velocity.sqrMagnitude > 0.01f) // Бросок (Q) — импульс по взгляду камеры + вращение.
            {
                _rb.linearVelocity = velocity; // Скорость броска.
                _rb.angularVelocity = new Vector3(velocity.z, -velocity.x, velocity.y) * 0.9f + new Vector3(0.6f, 0.3f, 0.5f); // Лёгкое комичное вращение.
            }
            else // Обычный выброс из рюкзака — просто падает под гравитацией.
            {
                _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero;
            }
            UpdateRecordPosition(); // Позиция для подбора/снимка.
        }

        // v1.48: жёсткое включение физики предмета: динамика, гравитация, WakeUp, все Collider включены и не триггеры.
        public void ForcePhysics()
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>(); if (_rb == null) _rb = gameObject.AddComponent<Rigidbody>(); // Тело на корне предмета.
            _rb.mass = 1.4f; _rb.isKinematic = false; _rb.useGravity = true; _rb.detectCollisions = true; // Динамика + гравитация.
            _rb.linearDamping = 0.06f; _rb.angularDamping = 0.75f; // Небольшое затухание, чтобы предмет не катился бесконечно.
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; _rb.interpolation = RigidbodyInterpolation.Interpolate; // Без проскоков сквозь грунт.
            Collider[] cols = GetComponentsInChildren<Collider>(true); // Все коллайдеры (визуал и дочерние).
            for (int i = 0; i < cols.Length; i++) { Collider c = cols[i]; if (c == null) continue; c.enabled = true; c.isTrigger = false; } // Активны, физические.
            _rb.WakeUp(); // Будим тело (не висит в воздухе).
        }

        void Update()
        {
            if (_rec != null && (_rec.Go == null || _rec.Taken || !_rec.Go.activeInHierarchy)) // Предмет подобран/удалён.
            {
                if (_rb != null) { _rb.isKinematic = true; _rb.detectCollisions = false; } // Останавливаем физику.
                Destroy(this); return; // Компонент больше не нужен.
            }
            if (_rb == null) { Destroy(this); return; } // Нет тела.
            float dt = Mathf.Min(Time.deltaTime, 0.05f); if (dt <= 0f) return; // Пауза.
            _age += dt;
            UpdateRecordPosition(); // Актуальная позиция для маркера/снимка/подбора.
            // Страховка от вылета под карту/в бесконечность: возвращаем на грунт (не оставляем висеть в воздухе).
            if (_world != null && _world.Planet != null)
            {
                Vector3 p = transform.position; float surf = _world.Planet.SurfaceHeight(p.x, p.z);
                if (p.y < surf - 25f) // Улетел ниже рельефа (например, сквозь щель).
                {
                    transform.position = new Vector3(p.x, surf + 0.35f, p.z); _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero; _rb.WakeUp();
                }
            }
            // Фиксация спокойного приземления: тело реально остановилось (не мгновенная нулевая скорость в апексе).
            bool slow = _rb.linearVelocity.sqrMagnitude < 0.03f && _rb.angularVelocity.sqrMagnitude < 0.15f;
            if (_age > 0.3f && slow) _slowTime += dt; else _slowTime = 0f;
            if (_slowTime > 0.35f) Settle(); // Успокоился на поверхности.
        }

        void UpdateRecordPosition()
        {
            if (_rec == null) return; // Нет записи.
            _rec.Pos = transform.position + Vector3.up * 0.45f; // Центр предмета над фреймом (визуал +0.18).
        }

        // Приземление: обновляем позицию записи, ускоряем снимок мира; Rigidbody/коллайдеры остаются включёнными (тело спит на грунте).
        void Settle()
        {
            _landed = true; _slowTime = 0f; UpdateRecordPosition(); // Финальная позиция.
            if (_world != null) CoopNetwork.NotifyWorldChanged(); // Сетевой снимок с финальной позицией.
            Sfx.PlaySpatial(SfxId.BeltLatch, transform.position, 0.45f, 0.9f, 1.0f, 14f, null, 0.04f); // Тихий звук падения предмета.
            Destroy(this); // Компонент полёта больше не нужен; физика/коллайдеры предмета остаются активными.
        }
    }
}
