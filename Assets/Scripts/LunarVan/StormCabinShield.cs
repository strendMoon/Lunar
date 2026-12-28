using System; // Func.
using UnityEngine; // MonoBehaviour, ParticleSystem, BoxCollider, Vector3, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.49: защита салона броневика от частиц лунной бури.
    /// 1) На все слои Particle System бури назначается модуль Triggers с внутренним коллайдером-триггером салона
    ///    (VanRig.StormCabinTrigger) и действием Inside = Kill — частицы, попавшие внутрь кабины, мгновенно уничтожаются.
    /// 2) Дополнительно в LateUpdate выполняется Bounds-фильтр: частицы, оказавшиеся внутри локального объёма салона
    ///    (на случай, если триггер не сработал в том же кадре), гасятся через SetParticles. Пыль и снег видны только
    ///    снаружи за стёклами и никогда не летают внутри закрытого салона.
    /// </summary>
    public class StormCabinShield : MonoBehaviour
    {
        public int KilledCount { get; private set; } // Сколько частиц погашено Bounds-фильтром (для тестов/лога).
        public int TriggerKillCount => KilledCount; // Псевдоним.
        public bool TriggerModuleConfigured { get; private set; } // Настроен ли модуль Triggers (Inside = Kill) на слоях бури.
        public BoxCollider CabinCollider => _collider; // Текущий коллайдер салона.

        Func<BoxCollider> _colliderGetter; // Откуда брать коллайдер салона (VanRig.StormCabinTrigger).
        ParticleSystem[] _systems = new ParticleSystem[0]; // Слои бури.
        ParticleSystem.Particle[] _buffer = new ParticleSystem.Particle[0]; // Буфер чтения/записи частиц.
        BoxCollider _collider; // Текущий коллайдер салона.
        Vector3 _center, _halfExtents; // Локальный объём салона.
        int _lastFrame = -1; // Кадр последней обработки.

        // Настраивает защиту: откуда брать коллайдер салона и какие слои частиц фильтровать.
        public void Configure(Func<BoxCollider> colliderGetter, ParticleSystem[] systems)
        {
            _colliderGetter = colliderGetter; // Геттер коллайдера.
            _systems = systems ?? new ParticleSystem[0]; // Слои.
            int max = 0; for (int i = 0; i < _systems.Length; i++) if (_systems[i] != null) max = Mathf.Max(max, Mathf.Max(64, _systems[i].main.maxParticles)); // Размер буфера.
            _buffer = new ParticleSystem.Particle[Mathf.Max(64, max)]; // Буфер.
            SyncTrigger(); // Сразу привязываем триггер.
        }

        // Привязывает коллайдер салона к модулю Triggers (Inside = Kill) всех слоёв бури; вызывается при смене фургона/старте.
        public void SyncTrigger()
        {
            if (_colliderGetter == null) return; // Не настроено.
            BoxCollider col = _colliderGetter(); // Коллайдер салона текущего фургона.
            if (col == null || col == _collider) return; // Нет/уже привязан.
            _collider = col; // Запоминаем.
            _center = col.center; _halfExtents = col.size * 0.5f; // Локальный объём салона (в координатах коллайдера).
            int layerBit = 1 << col.gameObject.layer; // Слой коллайдера (Default = 0).
            bool ok = false; // Настроен ли хотя бы один слой.
            for (int i = 0; i < _systems.Length; i++) // По всем слоям частиц бури.
            {
                ParticleSystem ps = _systems[i]; if (ps == null) continue; // Пропуск.
                ParticleSystem.TriggerModule trig = ps.trigger; // Модуль триггеров.
                trig.enabled = true; // Включаем.
                trig.inside = ParticleSystemOverlapAction.Kill; // Внутри салона — уничтожаем частицу.
                trig.outside = ParticleSystemOverlapAction.Ignore; // Снаружи — ничего.
                trig.enter = ParticleSystemOverlapAction.Ignore; // На входе — без событий (Inside сам убивает).
                trig.exit = ParticleSystemOverlapAction.Ignore; // На выходе — ничего.
                trig.radiusScale = 1f; // Полный радиус коллайдера.
                trig.SetCollider(0, col); // Внутренний коллайдер-триггер салона броневика.
                ParticleSystem.CollisionModule coll = ps.collision; // Модуль столкновений (маска слоёв, по которой работает триггер).
                coll.collidesWith = layerBit; // v1.37: только слой коллайдера салона — без столкновений с рельефом/декором.
                coll.enableDynamicColliders = true; // Триггер движется вместе с броневиком (динамический коллайдер).
                coll.enabled = true; // v1.37: модуль Triggers в Unity работает только при включённом Collision-модуле (раньше был выключен — частицы пролетали сквозь стёкла).
                ok = true; // Настроено.
            }
            TriggerModuleConfigured = ok; // Флаг для тестов.
        }

        // Позднее обновление: гасит частицы, оказавшиеся внутри локального объёма салона (страховка к Trigger Inside = Kill).
        void LateUpdate()
        {
            SyncTrigger(); // Держим коллайдер актуальным (перелёт/новый фургон).
            if (_collider == null || _systems == null || _systems.Length == 0) return; // Нечего фильтровать.
            if (Time.frameCount == _lastFrame) return; // Один раз за кадр.
            _lastFrame = Time.frameCount; // Запоминаем кадр.
            Transform ct = _collider.transform; // Трансформ коллайдера салона.
            for (int s = 0; s < _systems.Length; s++) // По слоям бури.
            {
                ParticleSystem ps = _systems[s]; if (ps == null) continue; // Пропуск.
                int n = ps.particleCount; if (n <= 0) continue; // Нет частиц.
                if (_buffer.Length < n) _buffer = new ParticleSystem.Particle[Mathf.Max(n, 64)]; // Буфер достаточного размера.
                n = ps.GetParticles(_buffer); // Читаем частицы.
                bool changed = false; // Есть ли погашенные.
                for (int i = 0; i < n; i++) // По частицам.
                {
                    ParticleSystem.Particle p = _buffer[i]; // Частица.
                    if (p.remainingLifetime <= 0f) continue; // Уже мертва.
                    Vector3 lp = ct.InverseTransformPoint(p.position) - _center; // В локальных координатах салона.
                    // v1.37: учитываем размер билборда — крупная частица (3–6 м) с центром снаружи всё равно пересекала бы корпус/стёкла; гасим и её.
                    float margin = p.GetCurrentSize(ps) * 0.72f + 0.12f;
                    if (Mathf.Abs(lp.x) > _halfExtents.x + margin || Mathf.Abs(lp.y) > _halfExtents.y + margin || Mathf.Abs(lp.z) > _halfExtents.z + margin) continue; // Снаружи — оставляем.
                    p.remainingLifetime = 0f; p.velocity = Vector3.zero; _buffer[i] = p; changed = true; KilledCount++; // Внутри салона (или пересекает его) — мгновенно гасим.
                }
                if (changed) ps.SetParticles(_buffer, n); // Применяем.
            }
        }

        // Находится ли мировая точка внутри объёма салона (для тестов/отладки).
        public bool IsInsideCabin(Vector3 worldPoint)
        {
            if (_collider == null) return false; // Нет коллайдера.
            Vector3 lp = _collider.transform.InverseTransformPoint(worldPoint) - _center; // Локально.
            return Mathf.Abs(lp.x) <= _halfExtents.x && Mathf.Abs(lp.y) <= _halfExtents.y && Mathf.Abs(lp.z) <= _halfExtents.z; // Внутри коробки.
        }
    }
}
