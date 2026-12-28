using UnityEngine; // Unity API.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.46: короткий баллистический полёт предмета, выброшенного на Q. Визуал/коллайдер подбора летит по дуге,
    /// при попадании в стоящего локального игрока (радиус корпуса) сбивает его в ragdoll, затем предмет приземляется
    /// в точке грунта и остаётся обычным подбираемым предметом (rec.Pos обновляется для сетевого снимка).
    /// </summary>
    public class ThrownPickupFlight : MonoBehaviour
    {
        public const float Gravity = 9.81f; // Гравитация полёта (как у Rigidbody).
        public const float HitRadius = 0.68f; // Радиус попадания в корпус игрока (м).
        public const float MaxFlightSeconds = 2.2f; // Страховочный предел полёта.

        WorldBootstrap _world; // Мир.
        WorldPickup _rec; // Запись предмета (обновляем Pos при полёте/приземлении).
        Vector3 _velocity; // Текущая скорость.
        float _age; // Время полёта.
        bool _landed; // Уже приземлился.
        bool _hitPlayer; // Уже сбил игрока (одно попадание).
        public bool Landed => _landed; // Приземлился ли предмет.
        public Vector3 Velocity => _velocity; // Текущая скорость (для тестов).
        public WorldPickup Record => _rec; // Запись предмета.

        // Запускает полёт из стартовой точки с начальной скоростью.
        public void Begin(WorldBootstrap world, WorldPickup rec, Vector3 startPos, Vector3 velocity)
        {
            _world = world; _rec = rec; _velocity = velocity; _age = 0f; _landed = false; _hitPlayer = false; // Состояние.
            transform.position = startPos; // Старт полёта (на высоте руки).
            if (_rec != null) _rec.Pos = startPos + Vector3.up * 0.6f; // Позиция для маркера/снимка.
        }

        void Update()
        {
            if (_landed) return; // Уже лежит.
            if (_rec != null && (_rec.Go == null || _rec.Taken)) { _landed = true; Destroy(this); return; } // Предмет подобрали/удалили — полёт не нужен.
            float dt = Mathf.Min(Time.deltaTime, 0.05f); if (dt <= 0f) return; // Защита от паузы/огромного шага.
            _age += dt; // Время полёта.
            _velocity += Vector3.down * Gravity * dt; // Баллистика.
            Vector3 next = transform.position + _velocity * dt; // Следующая точка.
            // Попадание в локального игрока (каждый клиент проверяет своего героя — состояние ragdoll синхронизируется NetworkVariable).
            if (!_hitPlayer && _world != null && _world.Player != null)
            {
                PlayerRig p = _world.Player; // Локальный игрок на этой машине.
                if (!p.IsDead && !p.IsRagdoll && p.Mode == PlayerMode.OnFoot) // Только стоящий на ногах пеший герой.
                {
                    Vector3 up = _world.Planet != null ? LunarMath.Up(p.transform.position, _world.Planet.Center) : Vector3.up; // Верх планеты.
                    Vector3 chest = p.transform.position + up * 1.15f; // Корпус игрока.
                    if ((next - chest).sqrMagnitude <= HitRadius * HitRadius && _velocity.sqrMagnitude >= RagdollController.HitRagdollSpeedThreshold * RagdollController.HitRagdollSpeedThreshold) // Попал в корпус на достаточной скорости.
                    {
                        _hitPlayer = true; // Одно попадание на полёт.
                        p.TryRagdollFromHit(_velocity, 1.0f); // Сбиваем с ног (ragdoll + сеть).
                    }
                }
            }
            // Приземление: луч вниз от следующей точки или высота рельефа.
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop); // Твёрдые поверхности (триггеры игнорируем).
            if (Physics.Raycast(next + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 1.3f, groundMask, QueryTriggerInteraction.Ignore) && next.y <= hit.point.y + 0.08f) // Коснулись поверхности.
            {
                Land(new Vector3(next.x, hit.point.y + 0.02f, next.z)); return; // Фиксируем.
            }
            if (_world != null && _world.Planet != null && next.y <= _world.Planet.SurfaceHeight(next.x, next.z) + 0.08f) // Коснулись рельефа (без коллайдера).
            {
                Land(new Vector3(next.x, _world.Planet.SurfaceHeight(next.x, next.z) + 0.03f, next.z)); return; // Фиксируем.
            }
            if (_age >= MaxFlightSeconds) { Land(next); return; } // Страховка.
            transform.position = next; // Летим дальше.
            if (_rec != null) _rec.Pos = next + Vector3.up * 0.6f; // Актуальная позиция для снимка.
        }

        // Приземление: фиксируем визуал/запись, звук падения, ускоряем сетевой снимок, удаляем компонент полёта.
        void Land(Vector3 p)
        {
            _landed = true; _velocity = Vector3.zero; transform.position = p; // Точка приземления.
            if (_rec != null) _rec.Pos = p + Vector3.up * 0.6f; // Позиция предмета на земле (как у обычного дропа).
            Sfx.PlaySpatial(SfxId.BeltLatch, p, 0.6f, 0.86f, 1.0f, 16f, null, 0.05f); // Короткий звук падения предмета.
            if (_world != null) CoopNetwork.NotifyWorldChanged(); // Снимок мира с финальной позицией.
            Destroy(this); // Компонент больше не нужен (сам предмет остаётся подбираемым).
        }
    }
}
