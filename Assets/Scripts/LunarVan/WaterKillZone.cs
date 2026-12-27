using UnityEngine; // MonoBehaviour, Vector3.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.16: уровень воды / токсичный океан. Если локальный игрок (или броневик с игроком внутри) опускается ниже уровня океана
    /// (PlanetTerrain.WaterLevel = −20 м), наступает окончательная смерть с причиной «Погружение в токсичные воды сектора»,
    /// проигрываются SFX всплеска и короткого замыкания скафандра. Далее DeathSystem показывает экран поражения (одиночка/все мертвы)
    /// либо орбитальный наблюдатель за живым напарником (кооп).
    /// </summary>
    public class WaterKillZone : MonoBehaviour
    {
        public float WaterLevel = PlanetTerrain.WaterLevel; // Уровень воды (м).
        public float KillDepthMeters = 0f; // Насколько ниже уровня воды должна опуститься точка игрока для срабатывания (0 — строго ниже поверхности).
        public int KillCount { get; private set; } // Сколько раз сработало затопление (диагностика/тесты).
        public int SfxPlays { get; private set; } // Сколько раз проиграны SFX всплеска/замыкания.
        public bool LastPlayerBelow { get; private set; } // Последняя проверка: игрок ниже уровня воды.
        public bool LastVehicleBelow { get; private set; } // Последняя проверка: броневик с игроком ниже уровня воды.
        public Vector3 LastKillPosition { get; private set; } // Мировая точка последнего срабатывания (на поверхности воды).
        public AudioSource LastSplashSource { get; private set; } // Созданный 3D-источник всплеска (для тестов).
        public AudioSource LastShortCircuitSource { get; private set; } // Созданный 3D-источник замыкания (для тестов).

        WorldBootstrap _world; // Мир.

        // Инициализация (вызывается из WorldBootstrap.Start после создания мира/игрока/DeathSystem).
        public void Initialize(WorldBootstrap world)
        {
            _world = world; WaterLevel = PlanetTerrain.WaterLevel; KillCount = 0; SfxPlays = 0; LastPlayerBelow = false; LastVehicleBelow = false; // Сброс.
        }

        public bool IsBelowWater(float y) => y < WaterLevel - KillDepthMeters; // Точка ниже уровня воды.

        void Update()
        {
            if (_world == null || _world.Player == null) return; // Мир не готов.
            PlayerRig p = _world.Player; // Локальный игрок.
            if (p.IsDead) { LastPlayerBelow = false; LastVehicleBelow = false; return; } // Уже мёртв — повторно не убиваем.
            WaterLevel = PlanetTerrain.WaterLevel; // Актуальный уровень океана.
            bool playerBelow = IsBelowWater(p.transform.position.y); // Игрок (пешком/в салоне/за рулём) ниже поверхности воды.
            VanRig van = _world.Van; // Броневик.
            bool inVan = p.Mode != PlayerMode.OnFoot && van != null; // Игрок внутри броневика.
            bool vehicleBelow = inVan && IsBelowWater(van.transform.position.y); // Броневик с игроком ушёл под воду (центр кузова ниже поверхности).
            LastPlayerBelow = playerBelow; LastVehicleBelow = vehicleBelow; // Диагностика.
            if (!playerBelow && !vehicleBelow) return; // Всё на суше/выше воды.
            KillLocalPlayer(p, playerBelow ? p.transform.position : van.transform.position); // Окончательная смерть в токсичной воде.
        }

        // Запускает финальную смерть от токсичной воды + SFX всплеска и короткого замыкания скафандра.
        void KillLocalPlayer(PlayerRig p, Vector3 sourcePos)
        {
            KillCount++; // Счётчик.
            Vector3 splashPos = new Vector3(sourcePos.x, WaterLevel + 0.15f, sourcePos.z); LastKillPosition = splashPos; // Точка на поверхности воды.
            // SFX всплеска и короткого замыкания скафандра (3D, группа SFX; слышно и в коопе рядом с местом падения).
            LastSplashSource = Sfx.PlaySpatial(SfxId.WaterSplash, splashPos, 0.95f, 1f, 6f, 95f); // Всплеск.
            LastShortCircuitSource = Sfx.PlaySpatial(SfxId.SuitShortCircuit, sourcePos, 0.9f, 1f, 3f, 65f); // Короткое замыкание.
            if (LastSplashSource != null) SfxPlays++; if (LastShortCircuitSource != null) SfxPlays++; // Учёт.
            if (p.Health != null) p.Health.ApplyFatal(DamageCause.ToxicOcean); else p.OnHealthDepleted(DamageCause.ToxicOcean); // Окончательная смерть (без респавна).
        }
    }
}
