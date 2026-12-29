using System.Collections.Generic; // List, Dictionary.
using UnityEngine; // GameObject, Transform, Renderer, Material, Vector3, Quaternion, Mathf, Collider.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.65: наполнение и визуальное разнообразие карты (вдохновение No Man's Sky / Subnautica).
    /// 1) Архитектура трассы: гигантские каменные арки над дорогой, скальные тоннели, ущелья со стенами и нависающими
    ///    уступами, природные каменные мосты — проём и колея всегда свободны (коллайдеры только по бокам).
    /// 2) Дальние ориентиры (Vista Landmarks): гигантские шпили, упавший орбитальный модуль, огромные кратерные кольца.
    /// 3) Плотный ковёр мелкого декора по обочинам и полям: биолюминесцентные деревья-грибы, папоротники, кораллы,
    ///    светящиеся кусты, валуны/осколки/галька, мелкие друзы кристаллов, ржавые трубы/вышки/плиты/контейнеры/маячки.
    /// Все объекты — общие FBX-префабы Env* (PBR + GPU Instancing), с LODGroup, DecorTag (Culling Distance) и Static.
    /// </summary>
    public partial class WorldBootstrap
    {
        // Публичная статистика v0.65 (для тестов/лога).
        public int VistaArchCount { get; private set; } // Каменные арки над трассой.
        public int VistaTunnelCount { get; private set; } // Скальные тоннели.
        public int VistaGorgeWallCount { get; private set; } // Стены ущелий с нависающими уступами.
        public int VistaBridgeCount { get; private set; } // Природные каменные мосты.
        public int VistaSpireCount { get; private set; } // Гигантские шпили.
        public int VistaCraterRingCount { get; private set; } // Огромные кратерные кольца.
        public int VistaShipCount { get; private set; } // Упавшие орбитальные модули.
        public int VistaCarpetCount { get; private set; } // Всего объектов плотного ковра.
        public int VistaCarpetFloraCount { get; private set; } // Флора ковра (грибы/папоротники/кораллы/кусты).
        public int VistaCarpetRockCount { get; private set; } // Камни/осколки/галька ковра.
        public int VistaCarpetCrystalCount { get; private set; } // Мелкие друзы кристаллов.
        public int VistaCarpetJunkCount { get; private set; } // Промышленный хлам.
        public int VistaBeaconCount { get; private set; } // Мигающие маячки хлама.
        public int VistaReservedBlockers => _vistaBlockers.Count; // Число занятых зон (диагностика).

        struct VistaBlocker { public float X, Z, R; } // Круг в плане, занятый архитектурой/крупным объектом.
        readonly List<VistaBlocker> _vistaBlockers = new List<VistaBlocker>(); // Занятые зоны.
        readonly List<Vector3> _vistaPlaced = new List<Vector3>(); // Уже поставленные объекты ковра (мин. дистанции).
        readonly List<Vector2> _vistaRoadReserved = new List<Vector2>(); // Занятые участки дороги (s, полу-длина) — тоннели/арки/мосты.
        uint _vistaState; // Детерминированный ГПСЧ.

        float VRand() => LunarMath.Next01(ref _vistaState); // 0..1.
        static Vector3 VFlat(Vector3 v) { v.y = 0f; return v; } // Горизонтальная проекция.

        // ——— Главная точка входа (вызывается после BuildEnvironmentModels до BuildWorldOptimizations) ———
        void BuildVistaAndCarpet()
        {
            if (Planet == null || _worldRoot == null) return; // Мир не готов.
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); // Замер.
            _vistaState = (uint)(CurrentSeed * 131071 + 7919); if (_vistaState == 0) _vistaState = 1; // Сид.
            _vistaBlockers.Clear(); _vistaPlaced.Clear(); _vistaRoadReserved.Clear(); // Сброс.
            VistaArchCount = VistaTunnelCount = VistaGorgeWallCount = VistaBridgeCount = VistaSpireCount = VistaCraterRingCount = VistaShipCount = 0; // Сброс.
            VistaCarpetCount = VistaCarpetFloraCount = VistaCarpetRockCount = VistaCarpetCrystalCount = VistaCarpetJunkCount = VistaBeaconCount = 0; // Сброс.
            float L = Planet.RouteActualLength; // Длина маршрута.
            BuildVistaArchitecture(L); // 1) Арки, тоннели, ущелья, каменные мосты.
            BuildVistaLandmarks(L); // 2) Шпили, упавший модуль, кратерные кольца.
            BuildVistaCarpet(L); // 3) Плотный ковёр флоры/камней/кристаллов/хлама вдоль дороги и в полях.
            Debug.Log($"[LunarVan] Vista & carpet (v0.65): arches={VistaArchCount}, tunnels={VistaTunnelCount}, gorgeWalls={VistaGorgeWallCount}, rockBridges={VistaBridgeCount}, spires={VistaSpireCount}, craterRings={VistaCraterRingCount}, fallenShips={VistaShipCount}, carpet={VistaCarpetCount} (flora={VistaCarpetFloraCount}, rocks={VistaCarpetRockCount}, crystals={VistaCarpetCrystalCount}, junk={VistaCarpetJunkCount}, beacons={VistaBeaconCount}), time={sw.ElapsedMilliseconds} ms"); // Лог.
        }

        // ——— Общие помощники размещения ———
        void VistaBlock(float x, float z, float r) { _vistaBlockers.Add(new VistaBlocker { X = x, Z = z, R = r }); } // Занять круг.

        bool VistaBlocked(float x, float z, float extra)
        {
            for (int i = 0; i < _vistaBlockers.Count; i++) { VistaBlocker b = _vistaBlockers[i]; float dx = x - b.X, dz = z - b.Z, rr = b.R + extra; if (dx * dx + dz * dz < rr * rr) return true; } // Архитектура/крупные объекты.
            IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; for (int i = 0; i < pois.Count; i++) { float dx = x - pois[i].XZ.x, dz = z - pois[i].XZ.y, rr = pois[i].Radius + 2.5f + extra; if (dx * dx + dz * dz < rr * rr) return true; } // Лут-зоны.
            if (InGroveClearing(x, z, 0.8f + extra)) return true; // v1.09: поляна у корней рощи — только кластер ресурсов, без ковра.
            if (NearOverlookXZ(x, z, 1.2f + extra)) return true; // v1.09: настил и перила смотровой площадки свободны от ковра.
            return false; // Свободно.
        }

        bool VistaPlaceOk(float x, float z, float minSpacing, float maxSlope)
        {
            if (x < PlanetTerrain.TerrainXMin + 215f || x > PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 215f || z < PlanetTerrain.TerrainZMin + 215f || z > PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 215f) return false; // Вне гор периметра.
            if (VistaBlocked(x, z, 0f)) return false; // Занято.
            if (maxSlope < 50f) { const float e = 1.8f; float sx = (Planet.SurfaceHeight(x + e, z) - Planet.SurfaceHeight(x - e, z)) / (2f * e), sz = (Planet.SurfaceHeight(x, z + e) - Planet.SurfaceHeight(x, z - e)) / (2f * e); if (Mathf.Sqrt(sx * sx + sz * sz) > maxSlope) return false; } // Слишком крутой склон.
            if (minSpacing > 0f) { float sp2 = minSpacing * minSpacing; for (int i = 0; i < _vistaPlaced.Count; i++) { Vector3 p = _vistaPlaced[i]; float dx = x - p.x, dz = z - p.z; if (dx * dx + dz * dz < sp2) return false; } } // Слишком близко к другому объекту ковра.
            return true; // Свободно.
        }

        // v0.65: ориентир должен быть реально вдали от ЛЮБОГО участка трассы (маршрут извивается, боковое смещение может попасть к другой петле).
        bool VistaFarFromRoute(Vector3 p, float minDist)
        {
            return p.x > PlanetTerrain.TerrainXMin + 215f && p.x < PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 215f &&
                   p.z > PlanetTerrain.TerrainZMin + 215f && p.z < PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 215f &&
                   Planet.DistanceToRoute(p) > minDist;
        }

        void VistaMark(float x, float z) { _vistaPlaced.Add(new Vector3(x, 0f, z)); } // Занять точку.

        bool VistaRoadArcClear(float s, float halfLen)
        {
            if (NearOverlookArc(s, 12f + halfLen)) return false; // v1.09: не ставим арки/тоннели/ущелья/мосты поверх смотровых площадок серпантина.
            for (int i = 0; i < _vistaRoadReserved.Count; i++) if (Mathf.Abs(_vistaRoadReserved[i].x - s) < _vistaRoadReserved[i].y + halfLen) return false; // Пересечение с аркой/тоннелем/мостом.
            return true; // Свободно.
        }

        void VistaReserveRoad(float s, float halfLen) { _vistaRoadReserved.Add(new Vector2(s, halfLen)); } // Зарезервировать участок дороги.

        float FindClearArc(float preferred, float range, float checkpointMargin)
        {
            float L = Planet.RouteActualLength; // Длина.
            for (float off = 0f; off <= range + 0.01f; off += 7f) // Расширяющийся поиск.
            {
                for (int sign = -1; sign <= 1; sign += 2) // В обе стороны.
                {
                    if (off == 0f && sign > 0) continue; // Ноль один раз.
                    float s = preferred + off * sign; // Кандидат.
                    if (s < 55f || s > L - 55f) continue; // В пределах трассы.
                    if (NearCheckpointArc(s, checkpointMargin) || Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, checkpointMargin + 12f)) continue; // Не на стоянке/мосту.
                    if (!VistaRoadArcClear(s, 18f)) continue; // Не пересекает другой объект.
                    float ang = Vector3.Angle(RoadForwardAt(Mathf.Max(1f, s - 12f)), RoadForwardAt(Mathf.Min(L - 1f, s + 12f))); if (ang > 20f) continue; // Не на крутом повороте.
                    return s; // Нашли.
                }
            }
            return -1f; // Не нашли.
        }

        string[] VistaDetails(string prefab)
        {
            switch (prefab)
            {
                case "MushroomTree_01": case "MushroomTree_02": return new[] { "Glow_B", "Glow_A", "Roots", "Detail" };
                case "Fern_01": case "Fern_02": return new[] { "Detail", "Base", "GlowTips" };
                case "CoralGrowth_01": return new[] { "Glow", "Base" };
                case "CoralGrowth_02": return new[] { "Detail", "Glow", "Base" };
                case "GlowBush_01": return new[] { "Detail", "Buds", "Glow" };
                case "RockBoulder_01": return new[] { "Pale", "Detail" };
                case "RockShard_01": return new[] { "Detail", "Shard_B" };
                case "PebbleCluster_01": return new[] { "Detail_B", "Detail_A" };
                case "CrystalSprout_01": return new[] { "Detail", "Shard_A", "Shard_B", "Glow" };
                case "RustPipe_01": return new[] { "Detail", "Flange", "Hazard", "Base" };
                case "FallenTower_01": return new[] { "Detail", "Cables", "Lamp", "Base" };
                case "ConcreteSlab_01": return new[] { "Rubble", "Rebar", "Hazard", "Slab_B" };
                case "OldContainer_01": return new[] { "Detail", "Ribs", "Hazard", "Interior", "Door" };
                case "BlinkBeacon_01": return new[] { "Detail", "Cage", "Antenna", "Hazard" };
                case "RockArch_01": case "RockArch_02": return new[] { "Arch_Glow", "Arch_Detail", "Arch_Crest" };
                case "RockTunnel_01": return new[] { "Tunnel_Glow", "Tunnel_Detail", "Tunnel_Crest" };
                case "CliffWall_01": case "CliffWall_02": return new[] { "Wall_Glow", "Wall_Detail", "Wall_Crest" };
                case "RockBridge_01": return new[] { "Bridge_Glow", "Bridge_Detail", "Bridge_Crest" };
                case "VistaSpire_01": return new[] { "Spire_Glow", "Spire_Detail", "Spire_Blades", "Spire_Ledge" };
                case "VistaSpire_02": return new[] { "Spire_Glow", "Spire_Detail", "Spire_Blades", "Spire_Ledge", "Spire_Crystals" };
                case "FallenOrbitalModule": return new[] { "Detail", "Hazard", "Windows", "SolarPanels", "Frame", "Wing", "ReactorGlow" };
                case "CraterRing_01": return new[] { "Ring_Glow", "Ring_Rubble", "Ring_Crystals", "Ring_Detail", "Ring_Spikes" };
                default: return null; // Без деталей.
            }
        }

        // Спавн экземпляра префаба окружения в мировом фрейме (модель масштабируется, фрейм остаётся единичным).
        Transform VistaSpawn(string prefabName, string frameName, Vector3 worldPos, Quaternion rotation, Vector3 scale, out Transform model)
        {
            model = null; // Результат.
            GameObject prefab = EnvPrefab(prefabName); if (prefab == null) return null; // Нет префаба.
            Transform frame = RuntimeKit.Child(frameName, _worldRoot, Vector3.zero, rotation); // Фрейм.
            frame.position = worldPos; // Мировая точка.
            model = SpawnEnvModel(prefab, frame, prefabName + "Model"); if (model == null) return frame; // Модель.
            model.localScale = scale; // Масштаб.
            return frame; // Готово.
        }

        // Навешивает LODGroup (2 уровня) и DecorTag (дистанция/плотность/детали LOD) на фрейм с моделью.
        void VistaFinish(Transform frame, Transform model, string prefabName, float height, int kind, float distanceScale, float densityRank, params string[] lodMainNames)
        {
            if (frame == null) return; // Нет фрейма.
            if (model != null) // Модель на месте.
            {
                Renderer[] all = ActiveVisualRenderers(model); // Все рендереры.
                Renderer[] sim = null; // Упрощённый набор.
                if (lodMainNames != null && lodMainNames.Length > 0) { List<Renderer> list = new List<Renderer>(); for (int i = 0; i < lodMainNames.Length; i++) { Renderer r = RendererDeep(model, lodMainNames[i]); if (r != null && !list.Contains(r)) list.Add(r); } if (list.Count > 0) sim = list.ToArray(); } // По именам основных узлов.
                if (sim != null && sim.Length >= all.Length) { List<Renderer> cut = new List<Renderer>(sim); while (cut.Count >= all.Length) cut.RemoveAt(cut.Count - 1); sim = cut.ToArray(); } // Упрощённый LOD строго легче.
                if (sim != null && sim.Length > 0) SetEnvironmentLod(frame, height, all, sim); else SetEnvironmentLod(frame, height, all); // LODGroup.
            }
            AddDecorTag(frame.gameObject, kind, distanceScale, densityRank, VistaDetails(prefabName)); // DecorTag.
        }

        // ——— 1. Архитектура трассы: арки, тоннели, ущелья, каменные мосты ———
        void BuildVistaArchitecture(float L)
        {
            // --- Гигантские каменные арки над дорогой (броневик проезжает сквозь проём) ---
            float[] archPref = { 520f, 1420f, 1850f, 3150f, 4380f, 5560f, 7240f }; // Предпочтительные дуги (вне чекпоинтов/мостов).
            for (int i = 0; i < archPref.Length; i++)
            {
                if (archPref[i] > L - 70f) continue; // За пределами этого маршрута (в запечённой сцене короче).
                float s = FindClearArc(archPref[i], 170f, 62f); if (s < 0f) continue; // Свободное место.
                if (NearCheckpointArc(s, 48f)) continue; // Не у стоянки.
                string prefab = (i % 2 == 0) ? "RockArch_01" : "RockArch_02"; // Вариант.
                float scale = Mathf.Lerp(1.0f, 1.16f, VRand()); // Масштаб.
                Vector3 pos = Planet.RouteWorldAt(s); Quaternion rot = Quaternion.LookRotation(RoadForwardAt(s), Vector3.up); // На дороге, поперёк.
                Transform model; Transform frame = VistaSpawn(prefab, $"VistaArch_{VistaArchCount + 1}", pos, rot, Vector3.one * scale, out model); if (frame == null) continue; // Спавн.
                VistaArchCount++; float h = 21f * scale; // Высота.
                AddSolidBox(frame, new Vector3(-14.3f * scale, 3.6f * scale, 0f), new Vector3(4.6f * scale, 9.0f * scale, 6.6f * scale)); // Левая опора (вне проезда).
                AddSolidBox(frame, new Vector3(14.3f * scale, 3.6f * scale, 0f), new Vector3(4.6f * scale, 9.0f * scale, 6.6f * scale)); // Правая опора.
                VistaBlock(Planet.RoutePointAt(s, 15.5f * scale).x, Planet.RoutePointAt(s, 15.5f * scale).z, 7.5f * scale); // Занято под левой опорой.
                VistaBlock(Planet.RoutePointAt(s, -15.5f * scale).x, Planet.RoutePointAt(s, -15.5f * scale).z, 7.5f * scale); // Под правой.
                VistaReserveRoad(s, 12f * scale); // Резерв вдоль дороги.
                VistaFinish(frame, model, prefab, h, 1, 2.0f, 1f, "Arch_Main", "Arch_Buttress"); // LOD/дистанция.
            }

            // --- Скальные тоннели (проём ~8×8 м, броневик проезжает насквозь) ---
            float[] tunnelPref = { 640f, 1540f, 3260f, 4560f, 5660f, 7420f }; // Предпочтительные дуги.
            for (int i = 0; i < tunnelPref.Length; i++)
            {
                if (tunnelPref[i] > L - 70f) continue; // Вне маршрута.
                float s = FindClearArc(tunnelPref[i], 150f, 70f); if (s < 0f) continue; // Свободное место.
                if (NearCheckpointArc(s, 55f)) continue; // Не у стоянки.
                if (!VistaRoadArcClear(s, 16f)) continue; // Не пересекает арку/мост.
                float scale = Mathf.Lerp(1.0f, 1.1f, VRand()); // Масштаб.
                Vector3 pos = Planet.RouteWorldAt(s); Quaternion rot = Quaternion.LookRotation(RoadForwardAt(s), Vector3.up); // Вдоль дороги.
                Transform model; Transform frame = VistaSpawn("RockTunnel_01", $"VistaTunnel_{VistaTunnelCount + 1}", pos, rot, Vector3.one * scale, out model); if (frame == null) continue; // Спавн.
                VistaTunnelCount++; // Счётчик.
                AddSolidBox(frame, new Vector3(-11.2f * scale, 4.2f * scale, 0f), new Vector3(4.6f * scale, 8.4f * scale, 20.0f * scale)); // Левая стена (вне проёма).
                AddSolidBox(frame, new Vector3(11.2f * scale, 4.2f * scale, 0f), new Vector3(4.6f * scale, 8.4f * scale, 20.0f * scale)); // Правая стена.
                Vector3 bl = Planet.RoutePointAt(s, 13.0f * scale), br = Planet.RoutePointAt(s, -13.0f * scale); VistaBlock(bl.x, bl.z, 9.0f * scale); VistaBlock(br.x, br.z, 9.0f * scale); // Занятые зоны.
                VistaReserveRoad(s, 15f * scale); // Резерв вдоль дороги.
                VistaFinish(frame, model, "RockTunnel_01", 16f * scale, 1, 1.9f, 1f, "Tunnel_L", "Tunnel_R", "Tunnel_Top"); // LOD/дистанция.
            }

            // --- Узкие скальные ущелья с нависающими уступами (стены по обеим сторонам дороги) ---
            float[,] gorges = { { 350f, 540f }, { 1140f, 1370f }, { 1650f, 1900f }, { 3050f, 3340f }, { 4100f, 4370f }, { 5050f, 5290f }, { 5470f, 5750f }, { 7110f, 7360f } }; // Участки ущелий.
            for (int g = 0; g < gorges.GetLength(0); g++)
            {
                float s0 = gorges[g, 0], s1 = gorges[g, 1]; if (s0 > L - 80f) continue; // Вне маршрута.
                s1 = Mathf.Min(s1, L - 60f); // Обрезка.
                for (float s = s0; s <= s1; s += 26f)
                {
                    if (NearCheckpointArc(s, 46f) || Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, 78f)) continue; // Не у стоянок/мостов.
                    if (!VistaRoadArcClear(s, 8f)) continue; // Не перекрываем арки/тоннели.
                    for (int sideI = -1; sideI <= 1; sideI += 2) // Обе стороны.
                    {
                        int side = sideI; float lat = side * 16.6f; // Внутренняя грань стены вне полки дороги.
                        Vector3 p = Planet.RoutePointAt(s, lat); // Точка на грунте.
                        // На поворотах проверяем, что стена не наезжает на полотно.
                        Vector3 pin = Planet.RoutePointAt(s, side * 11.6f); if (Planet.DistanceToRoute(pin) < 11.0f) continue; // Слишком близко к дороге.
                        string prefab = (VRand() < 0.55f) ? "CliffWall_01" : "CliffWall_02"; // Вариант стены.
                        Vector3 scale = new Vector3(Mathf.Lerp(0.9f, 1.18f, VRand()), Mathf.Lerp(0.80f, 1.25f, VRand()), Mathf.Lerp(0.92f, 1.10f, VRand())); // Неоднородный масштаб.
                        Quaternion rot = Quaternion.LookRotation(RoadForwardAt(s), Vector3.up); if (side < 0) rot = rot * Quaternion.Euler(0f, 180f, 0f); // Локальный +X — наружу от дороги.
                        rot = rot * Quaternion.Euler(0f, Mathf.Lerp(-5f, 5f, VRand()), 0f); // Небольшой разворот.
                        Vector3 gpos = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z) - 0.4f, p.z); // Слегка утоплена в грунт.
                        Transform model; Transform frame = VistaSpawn(prefab, $"VistaGorgeWall_{VistaGorgeWallCount + 1}", gpos, rot, scale, out model); if (frame == null) continue; // Спавн.
                        VistaGorgeWallCount++; // Счётчик.
                        AddSolidBox(frame, new Vector3(5.4f * scale.x, 7.0f * scale.y, 0f), new Vector3(8.4f * scale.x, 14.0f * scale.y, 25.0f * scale.z)); // Коллайдер тела стены (вне дороги).
                        VistaBlock(p.x + (side > 0 ? 4f : -4f), p.z, 13f); // Занятая зона у стены.
                        VistaFinish(frame, model, prefab, 22f * scale.y, 1, 1.55f, 1f, "Wall_Main", "Wall_Ledge"); // LOD/дистанция.
                    }
                }
            }

            // --- Природные каменные мосты высоко над дорогой ---
            float[] bridgePref = { 1260f, 4310f, 7210f }; // Предпочтительные дуги.
            for (int i = 0; i < bridgePref.Length; i++)
            {
                if (bridgePref[i] > L - 70f) continue; // Вне маршрута.
                float s = FindClearArc(bridgePref[i], 130f, 55f); if (s < 0f) continue; // Свободное место.
                if (NearCheckpointArc(s, 45f)) continue; // Не у стоянки.
                if (!VistaRoadArcClear(s, 11f)) continue; // Не пересекает арку/тоннель.
                float scale = Mathf.Lerp(1.0f, 1.12f, VRand()); // Масштаб.
                Vector3 pos = Planet.RouteWorldAt(s); Quaternion rot = Quaternion.LookRotation(RoadForwardAt(s), Vector3.up); // Поперёк дороги.
                Transform model; Transform frame = VistaSpawn("RockBridge_01", $"VistaRockBridge_{VistaBridgeCount + 1}", pos, rot, Vector3.one * scale, out model); if (frame == null) continue; // Спавн.
                VistaBridgeCount++; // Счётчик.
                VistaBlock(Planet.RoutePointAt(s, 19f * scale).x, Planet.RoutePointAt(s, 19f * scale).z, 8f * scale); // Занятые зоны у опор.
                VistaBlock(Planet.RoutePointAt(s, -19f * scale).x, Planet.RoutePointAt(s, -19f * scale).z, 8f * scale); // Вторая опора.
                VistaFinish(frame, model, "RockBridge_01", 20f * scale, 1, 2.1f, 1f, "Bridge_Main", "Bridge_Top"); // LOD/дистанция.
            }
        }

        // v1.53: проверка площадки под гигантское кратерное кольцо (радиус ~68*scale): перепад высот не больше 6 м (без склонов/обрывов/каньонов).
        // Возвращает минимальную высоту грунта под кольцом — по ней кольцо потом опускается до плотного контакта с землёй.
        bool VistaRingFootingOk(Vector3 center, float scale, out float minH)
        {
            minH = float.MaxValue; float maxH = float.MinValue; float outer = 68f * scale; // Внешний радиус кольца в метрах.
            for (int k = 0; k < 24; k++) // По азимуту.
            {
                float a = k * Mathf.PI * 2f / 24f, ca = Mathf.Cos(a), sa = Mathf.Sin(a); // Направление.
                for (int r = 0; r < 5; r++) // От центра к внешнему краю кольца.
                {
                    float rr = outer * (r == 0 ? 0f : (r == 1 ? 0.35f : (r == 2 ? 0.65f : (r == 3 ? 0.9f : 1f)))); // Радиус выборки.
                    float h = Planet.SurfaceHeight(center.x + ca * rr, center.z + sa * rr); // Высота грунта.
                    if (h < minH) minH = h; if (h > maxH) maxH = h; // Диапазон.
                }
            }
            if (maxH - minH > 6f) return false; // Перепад больше 6 м — склон/обрыв/каньон: кольцо висело бы в воздухе.
            return true; // Площадка достаточно ровная.
        }

        // ——— 2. Дальние ориентиры: гигантские шпили, упавший орбитальный модуль, огромные кратерные кольца ———
        void BuildVistaLandmarks(float L)
        {
            // --- Гигантские инопланетные шпили на горизонте (по обе стороны трассы) ---
            float[] spireS = { 380f, 900f, 1520f, 2180f, 2830f, 3410f, 3960f, 4520f, 5110f, 5710f, 6260f, 6810f, 7350f, 7770f }; // Вдоль маршрута.
            for (int i = 0; i < spireS.Length; i++)
            {
                if (spireS[i] > L - 80f) continue; // Вне маршрута.
                float s = spireS[i]; int side = (i % 2 == 0) ? -1 : 1; Vector3 p = Vector3.zero; bool found = false; // Ищем безопасное место вдали от дороги.
                for (int att = 0; att < 8 && !found; att++) // Несколько попыток: стороны/удалённость.
                {
                    float latMag = Mathf.Lerp(150f, 310f, VRand()); int sd = (att % 3 == 2) ? -side : side; Vector3 cand = Planet.RoutePointAt(s, sd * latMag); // Кандидат.
                    if (!VistaFarFromRoute(cand, 135f)) continue; // Слишком близко к другой петле трассы/периметру.
                    const float e = 8f; float sx0 = (Planet.SurfaceHeight(cand.x + e, cand.z) - Planet.SurfaceHeight(cand.x - e, cand.z)) / (2f * e), sz0 = (Planet.SurfaceHeight(cand.x, cand.z + e) - Planet.SurfaceHeight(cand.x, cand.z - e)) / (2f * e); if (Mathf.Sqrt(sx0 * sx0 + sz0 * sz0) > 1.1f) continue; // Слишком круто.
                    p = cand; found = true; // Нашли.
                }
                if (!found) continue; // Нет места.
                string prefab = (VRand() < 0.55f) ? "VistaSpire_01" : "VistaSpire_02"; // Вариант.
                float scale = Mathf.Lerp(1.20f, 1.85f, VRand()); // Гигантский масштаб (до ~115 м).
                Quaternion rot = Quaternion.Euler(0f, VRand() * 360f, 0f); // Случайный разворот.
                Transform model; Transform frame = VistaSpawn(prefab, $"VistaSpire_{VistaSpireCount + 1}", p, rot, Vector3.one * scale, out model); if (frame == null) continue; // Спавн.
                VistaSpireCount++; // Счётчик.
                AddSolidSphere(frame, new Vector3(0f, 6f * scale, 0f), 9f * scale); // Простой коллайдер основания (далеко от дороги).
                VistaFinish(frame, model, prefab, 58f * scale, 1, 2.8f, 1f, "Spire_Main", "Spire_Ledge"); // LOD/дистанция (силуэт в тумане).
                VistaBlock(p.x, p.z, 18f * scale); // Занятая зона.
            }

            // --- Упавший массивный орбитальный модуль/корабль вдали ---
            if (L > 420f)
            {
                float shipS = L > 3000f ? 3650f : L * 0.62f; // В дальней части маршрута.
                Vector3 p = Vector3.zero; bool shipFound = false; float[] shipLatCand = L > 3000f ? new[] { -235f, -290f, 235f, -180f, 290f } : new[] { -155f, 155f }; // Кандидаты вдали от трассы.
                for (int ci = 0; ci < shipLatCand.Length && !shipFound; ci++) { Vector3 cand = Planet.RoutePointAt(shipS + ci * 14f, shipLatCand[ci]); if (VistaFarFromRoute(cand, 125f)) { p = cand; shipFound = true; } } // Ищем безопасное место.
                if (shipFound)
                {
                    Vector3 toRoute = VFlat(Planet.RoutePointAt(shipS, 0f) - p); if (toRoute.sqrMagnitude < 1f) toRoute = Vector3.forward; // Направление к дороге.
                    Quaternion rot = Quaternion.LookRotation(toRoute.normalized, Vector3.up) * Quaternion.Euler(0f, 18f, 0f); // Нос/крыло к дороге.
                    float scale = L > 3000f ? 1.25f : 0.65f; // В короткой сцене меньше.
                    Transform model; Transform frame = VistaSpawn("FallenOrbitalModule", "VistaFallenShip_1", p + Vector3.down * (1.5f * scale), rot, Vector3.one * scale, out model); // Спавн.
                    if (frame != null)
                    {
                        VistaShipCount++; // Счётчик.
                        AddSolidSphere(frame, new Vector3(-10f * scale, 8f * scale, 0f), 8.5f * scale); // Корпус.
                        AddSolidSphere(frame, new Vector3(12f * scale, 10f * scale, -1f * scale), 7.5f * scale); // Второй отсек.
                        AddSolidSphere(frame, new Vector3(-30f * scale, 4f * scale, 2f * scale), 6f * scale); // Зарывшийся нос.
                        VistaFinish(frame, model, "FallenOrbitalModule", 32f * scale, 1, 3.4f, 1f, "Hull", "Hull_Dark", "Frame"); // LOD/дистанция.
                        AddDecorLight(frame, "BeaconLight", new Vector3(-4f * scale, 14f * scale, -6f * scale), new Color(0.42f, 1f, 0.68f), 2.4f, 26f * scale); // Тусклое зелёное свечение реактора.
                        AddDecorLight(frame, "BeaconLight", new Vector3(18f * scale, 15f * scale, -4f * scale), new Color(1f, 0.55f, 0.25f), 1.8f, 24f * scale); // Аварийный янтарный огонь.
                        VistaBlock(p.x, p.z, 40f * scale); // Занятая зона.
                    }
                }
            }

            // --- Огромные кратерные кольца на горизонте ---
            float[,] rings = { { 760f, 235f, 1.25f }, { 2860f, -280f, 1.5f }, { 4820f, 260f, 1.35f }, { 6860f, -245f, 1.6f } }; // (s, lateral, масштаб).
            for (int i = 0; i < rings.GetLength(0); i++)
            {
                if (rings[i, 0] > L - 80f) continue; // Вне маршрута.
                float scale = rings[i, 2] * (L < 3000f ? 0.75f : 1f); // Масштаб.
                float needDist = 42f * scale + 28f; Vector3 p = Vector3.zero; bool ringFound = false; float ringMinH = 0f; // Нужна дистанция от любой трассы (внешний радиус + запас) и ровная площадка.
                for (int att = 0; att < 8 && !ringFound; att++)
                {
                    float latMag = rings[i, 1] * (L < 3000f ? 0.62f : 1f) + att * 18f; int sd = ((rings[i, 1] < 0f) ? -1 : 1) * ((att % 3 == 2) ? -1 : 1); Vector3 cand = Planet.RoutePointAt(rings[i, 0] + (att % 2) * 12f, sd * latMag); // Кандидат.
                    if (!VistaFarFromRoute(cand, needDist)) continue; // Слишком близко к трассе/периметру.
                    if (!VistaRingFootingOk(cand, scale, out float minH)) continue; // v1.53: склон/обрыв/каньон под кольцом — гигантские овальные камни висели бы в воздухе, такое кольцо не ставим.
                    p = cand; ringMinH = minH; ringFound = true; // Подходит.
                }
                if (!ringFound) continue; // Нет места.
                Quaternion rot = Quaternion.Euler(0f, VRand() * 360f, 0f); // Разворот.
                Transform model; Transform frame = VistaSpawn("CraterRing_01", $"VistaCraterRing_{VistaCraterRingCount + 1}", p + Vector3.down * 1.2f, rot, Vector3.one * scale, out model); if (frame == null) continue; // Спавн.
                // v1.53: опускаем/поднимаем кольцо так, чтобы его нижняя геометрия плотно опиралась на самый низкий участок грунта под кольцом (ни один камень не висит в воздухе).
                Renderer[] ringRends = frame.GetComponentsInChildren<Renderer>(true); // Все части кольца.
                if (ringRends.Length > 0)
                {
                    Bounds rb = ringRends[0].bounds; for (int ri = 1; ri < ringRends.Length; ri++) if (ringRends[ri] != null) rb.Encapsulate(ringRends[ri].bounds); // Общий AABB кольца.
                    float dy = (ringMinH - 0.2f) - rb.min.y; // Сдвиг по Y до контакта с грунтом.
                    if (Mathf.Abs(dy) > 0.001f) frame.position += Vector3.up * dy; // Применяем.
                }
                VistaCraterRingCount++; // Счётчик.
                VistaFinish(frame, model, "CraterRing_01", 28f * scale, 1, 3.0f, 1f, "Ring_Stones", "Ring_Spikes"); // LOD/дистанция.
                AddDecorLight(frame, "CrystalLight", new Vector3(0f, 15f * scale, 0f), new Color(0.38f, 0.9f, 1f), 2.0f, 34f * scale); // Холодное свечение кристаллов кольца (High/Ultra).
                VistaBlock(p.x, p.z, 46f * scale); // Занятая зона.
            }
        }

        // ——— 3. Плотный ковёр флоры/камней/кристаллов/хлама вдоль трассы и в полях ———
        string PickCarpetAsset(PlanetTerrain.BiomeType biome, float r)
        {
            int b = (int)biome; // 0 лес, 1 индустрия, 2 разломы, 3 гейзеры.
            if (b == 0) // Кристальный лес: бирюза/изумруд/фиолет/янтарь.
            {
                if (r < 0.18f) return "Fern_01"; if (r < 0.34f) return "Fern_02"; if (r < 0.46f) return "GlowBush_01"; if (r < 0.53f) return "CoralGrowth_01"; if (r < 0.57f) return "MushroomTree_02";
                if (r < 0.63f) return "RockBoulder_01"; if (r < 0.72f) return "RockShard_01"; if (r < 0.82f) return "PebbleCluster_01"; if (r < 0.94f) return "CrystalSprout_01";
                if (r < 0.96f) return "RustPipe_01"; if (r < 0.98f) return "ConcreteSlab_01"; return "BlinkBeacon_01";
            }
            if (b == 1) // Индустриальный каньон: больше хлама.
            {
                if (r < 0.07f) return "Fern_02"; if (r < 0.13f) return "GlowBush_01"; if (r < 0.17f) return "MushroomTree_01";
                if (r < 0.23f) return "RockBoulder_01"; if (r < 0.31f) return "RockShard_01"; if (r < 0.40f) return "PebbleCluster_01"; if (r < 0.50f) return "CrystalSprout_01";
                if (r < 0.62f) return "RustPipe_01"; if (r < 0.73f) return "ConcreteSlab_01"; if (r < 0.80f) return "FallenTower_01"; if (r < 0.89f) return "OldContainer_01"; return "BlinkBeacon_01";
            }
            if (b == 2) // Кратерный разлом: кораллы и кристаллы.
            {
                if (r < 0.12f) return "CoralGrowth_01"; if (r < 0.23f) return "CoralGrowth_02"; if (r < 0.29f) return "Fern_01"; if (r < 0.33f) return "GlowBush_01";
                if (r < 0.43f) return "RockBoulder_01"; if (r < 0.53f) return "RockShard_01"; if (r < 0.62f) return "PebbleCluster_01"; if (r < 0.84f) return "CrystalSprout_01";
                if (r < 0.90f) return "RustPipe_01"; if (r < 0.94f) return "ConcreteSlab_01"; if (r < 0.97f) return "FallenTower_01"; return "BlinkBeacon_01";
            }
            // Гейзерное/споровое плато: светящиеся кусты, папоротники, грибы, кристаллы.
            if (r < 0.12f) return "Fern_01"; if (r < 0.22f) return "Fern_02"; if (r < 0.35f) return "GlowBush_01"; if (r < 0.41f) return "MushroomTree_01"; if (r < 0.45f) return "MushroomTree_02";
            if (r < 0.51f) return "RockBoulder_01"; if (r < 0.61f) return "RockShard_01"; if (r < 0.71f) return "PebbleCluster_01"; if (r < 0.90f) return "CrystalSprout_01";
            if (r < 0.93f) return "RustPipe_01"; if (r < 0.96f) return "ConcreteSlab_01"; return "BlinkBeacon_01";
        }

        Transform SpawnCarpet(string prefabName, string prefix, Vector3 groundPos, float yaw, float scale, int variantSeed)
        {
            Vector3 pos = new Vector3(groundPos.x, Planet.SurfaceHeight(groundPos.x, groundPos.z), groundPos.z); // Точно на поверхности.
            if (prefabName.StartsWith("Crystal")) pos = CrystalGroundPoint(pos, 0f); // v1.57: мелкие кристаллы — по Raycast до рельефа.
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f); // Случайный разворот вокруг Y.
            Transform model; Transform frame = VistaSpawn(prefabName, $"{prefix}_{VistaCarpetCount + 1}", pos, rot, Vector3.one * scale, out model); if (frame == null) return null; // Спавн.
            if (model != null) // Лёгкое заглубление в грунт, чтобы на склонах не было зазора под основанием.
            {
                float sink = prefabName.StartsWith("RockBoulder") || prefabName.StartsWith("RockShard") ? 0.16f * scale : (prefabName == "PebbleCluster_01" ? 0.07f * scale : (prefabName.StartsWith("Crystal") ? CrystalGroundSink : 0.04f * scale)); // v1.57: кристаллы заглублены на 0.38 м.
                model.localPosition = new Vector3(0f, -sink, 0f); // Модель чуть ниже фрейма (фрейм остаётся на поверхности).
            }
            // Категория/высота/дистанция/коллайдеры.
            bool flora = prefabName.StartsWith("Fern") || prefabName.StartsWith("Coral") || prefabName.StartsWith("GlowBush") || prefabName.StartsWith("Mushroom");
            bool rock = prefabName.StartsWith("Rock") || prefabName.StartsWith("Pebble");
            bool cry = prefabName.StartsWith("Crystal");
            bool junk = prefabName.StartsWith("Rust") || prefabName.StartsWith("FallenTower") || prefabName.StartsWith("Concrete") || prefabName.StartsWith("OldContainer") || prefabName.StartsWith("Blink");
            bool big = prefabName.StartsWith("Mushroom") || prefabName.StartsWith("OldContainer") || prefabName.StartsWith("FallenTower") || prefabName.StartsWith("Blink") || prefabName.StartsWith("Rock") || prefabName.StartsWith("Pebble") || prefabName.StartsWith("RustPipe") || prefabName.StartsWith("Concrete"); // v1.53: все камни/валуны/осколки/галька — крупный слой без pop-in.
            if (flora) VistaCarpetFloraCount++; else if (rock) VistaCarpetRockCount++; else if (cry) VistaCarpetCrystalCount++; // Счётчики.
            if (junk) { VistaCarpetJunkCount++; if (prefabName == "BlinkBeacon_01") VistaBeaconCount++; } // Хлам/маячки.
            VistaCarpetCount++; // Всего.
            // Вариант цвета кристаллов: циан/фиолет/магента/янтарь (общие Env*-материалы, инстансинг сохраняется).
            if (prefabName == "CrystalSprout_01" && variantSeed % 4 != 0)
            {
                string cm = variantSeed % 4 == 1 ? "EnvCrystalViolet" : (variantSeed % 4 == 2 ? "EnvCrystalAmber" : "EnvCrystalMagenta"); Material mat = EnvMat(cm); // Цвет.
                if (mat != null) RemapEnvMaterials(model, new Dictionary<string, Material> { { "EnvCrystalCyan", mat } }); // Подменяем только кристалл (стекло остаётся).
            }
            // Мигающий маячок: PulseGlow на узле Lamp + редкий тёплый свет.
            if (prefabName == "BlinkBeacon_01" && model != null)
            {
                Transform lamp = FindDeepEnv(model, "Lamp"); Renderer lr = lamp != null ? lamp.GetComponent<Renderer>() : null; // Лампа.
                if (lr != null)
                {
                    PulseGlow pg = lamp.gameObject.AddComponent<PulseGlow>(); pg.Target = lr; // Мигание.
                    Color lc = variantSeed % 3 == 0 ? new Color(1f, 0.34f, 0.22f) : (variantSeed % 3 == 1 ? new Color(1f, 0.62f, 0.25f) : new Color(0.42f, 0.92f, 1f)); // Цвет.
                    pg.Color = lc; pg.MinIntensity = 0.08f; pg.MaxIntensity = 0.95f; pg.Speed = 0.7f + (variantSeed % 5) * 0.17f; pg.Phase = variantSeed * 0.73f; // Параметры.
                    if (variantSeed % 3 == 0) AddDecorLight(frame, "BeaconLight", new Vector3(0f, 2.9f * scale, 0f), lc, 0.95f, 8f); // Тёплый/холодный огонёк на High/Ultra.
                }
            }
            // Простые коллайдеры только для крупных/средних объектов вне дороги.
            if (prefabName.StartsWith("Mushroom")) AddSolidCapsule(frame, new Vector3(0f, 2.3f * scale, 0f), Mathf.Max(0.35f, 0.50f * scale), Mathf.Max(2.0f, 4.6f * scale)); // Ствол-ножка.
            else if (prefabName == "OldContainer_01") AddSolidBox(frame, new Vector3(0f, 1.3f * scale, 0f), new Vector3(2.55f * scale, 2.5f * scale, 5.3f * scale)); // Контейнер.
            else if (prefabName == "FallenTower_01") AddSolidBox(frame, new Vector3(0f, 1.3f * scale, 0f), new Vector3(3.0f * scale, 2.6f * scale, 8.4f * scale)); // Вышка.
            else if (prefabName == "RustPipe_01") AddSolidBox(frame, new Vector3(0f, 0.45f * scale, 0f), new Vector3(1.6f * scale, 0.9f * scale, 4.6f * scale)); // Трубы.
            else if (prefabName == "ConcreteSlab_01") AddSolidBox(frame, new Vector3(0f, 0.25f * scale, 0f), new Vector3(3.2f * scale, 0.5f * scale, 2.2f * scale)); // Плиты.
            else if (prefabName == "BlinkBeacon_01") AddSolidBox(frame, new Vector3(0f, 1.6f * scale, 0f), new Vector3(0.5f * scale, 3.2f * scale, 0.5f * scale)); // Столб маячка.
            else if (prefabName == "RockBoulder_01" && scale >= 0.80f) { frame.gameObject.layer = Layers.Prop; AddSolidCapsule(frame, new Vector3(0f, 0.58f * scale, 0f), 0.86f * scale, 1.55f * scale); } // v1.09: крупный валун — твёрдая капсула на слое Prop, не проходим насквозь.
            // LODGroup + DecorTag + Culling Distance.
            int kind = big ? 1 : 0; float dist = big ? Mathf.Lerp(0.82f, 1.15f, VRand()) : Mathf.Lerp(0.85f, 1.15f, VRand()); // Тип/дистанция.
            if (prefabName == "VistaSpire_01" || prefabName == "VistaSpire_02") { } // Заглушка (не используется для ковра).
            float dens = big ? 1f : Mathf.Lerp(0.30f, 1f, VRand()); // Плотность мелкого декора зависит от пресета.
            float h = prefabName.StartsWith("Mushroom") ? 7f * scale : (prefabName == "OldContainer_01" ? 2.7f * scale : (prefabName == "FallenTower_01" ? 3.0f * scale : (prefabName == "BlinkBeacon_01" ? 3.2f * scale : (prefabName == "RockBoulder_01" ? 1.8f * scale : (prefabName == "RustPipe_01" ? 0.9f * scale : 1.6f * scale))))); // Высота для LOD.
            string mainA = CarpetMainName(prefabName, true), mainB = CarpetMainName(prefabName, false); // Основные узлы для упрощённого LOD.
            VistaFinish(frame, model, prefabName, h, kind, dist, dens, mainA, mainB); // LODGroup + DecorTag.
            return frame; // Готово.
        }

        string CarpetPrefix(string prefabName)
        {
            if (prefabName.StartsWith("Mushroom")) return "MushroomTree";
            if (prefabName.StartsWith("Fern")) return "AlienFern";
            if (prefabName.StartsWith("Coral")) return "CoralGarden";
            if (prefabName == "GlowBush_01") return "GlowBush";
            if (prefabName == "CrystalSprout_01") return "FieldCrystal";
            if (prefabName.StartsWith("Rock") || prefabName.StartsWith("Pebble")) return "FieldRock";
            if (prefabName == "BlinkBeacon_01") return "JunkBeacon";
            if (prefabName == "OldContainer_01") return "JunkContainer";
            if (prefabName == "FallenTower_01") return "JunkTower";
            if (prefabName == "ConcreteSlab_01") return "JunkSlab";
            return "JunkPipe";
        }

        string CarpetMainName(string prefabName, bool first)
        {
            switch (prefabName)
            {
                case "MushroomTree_01": case "MushroomTree_02": return first ? "Stem" : "Cap_A";
                case "Fern_01": case "Fern_02": return first ? "Fronds" : "Blades";
                case "CoralGrowth_01": return first ? "Branches" : "Base";
                case "CoralGrowth_02": return first ? "Fan_A" : "Fan_B";
                case "GlowBush_01": return first ? "Bush_A" : "Bush_B";
                case "RockBoulder_01": return first ? "Main" : "Side";
                case "RockShard_01": return first ? "Body" : "Shard_A";
                case "PebbleCluster_01": return first ? "Main" : "Detail_A";
                case "CrystalSprout_01": return first ? "RockBase" : "Core";
                case "RustPipe_01": return first ? "Pipe_A" : "Pipe_B";
                case "FallenTower_01": return first ? "Mast" : "Dish";
                case "ConcreteSlab_01": return first ? "Slab_A" : "Slab_B";
                case "OldContainer_01": return first ? "Body" : "Door";
                case "BlinkBeacon_01": return first ? "Post" : "Base";
                default: return first ? "Main" : "Detail";
            }
        }

        void BuildVistaCarpet(float L)
        {
            const float roadClear = 10.9f; // Полотно ±9 м + запас; ковёр начинается сразу за обочиной.
            // --- Плотная полоса вдоль трассы (шаг ~8,4 м, обе стороны; распределение сгущается к дороге) ---
            for (float s = 15f; s < L - 17f; s += 5.4f)
            {
                if (NearCheckpointArc(s, 14f) || Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, 10f)) continue; // Стоянки/мосты пропускаем.
                for (int sideI = -1; sideI <= 1; sideI += 2) // Обе обочины.
                {
                    if (VRand() < 0.06f) continue; // Небольшие естественные проплешины.
                    float ss = Mathf.Clamp(s + (VRand() - 0.5f) * 5.0f, 12f, L - 12f); // Разброс вдоль.
                    float lat = sideI * Mathf.Lerp(roadClear, 36f, Mathf.Pow(VRand(), 2.45f)); // Ближе к дороге плотнее.
                    Vector3 p = Planet.RoutePointAt(ss, lat); // Точка на поверхности.
                    if (Planet.IsNearRoute(p.x, p.z, 10.4f)) continue; // Полотно и ближняя обочина свободны для проезда.
                    if (!VistaPlaceOk(p.x, p.z, 1.20f, 0.95f)) continue; // Свободно/не круто/не слипается.
                    PlanetTerrain.BiomeType biome = Planet.BiomeTypeAt(ss); // Биом.
                    float r = VRand(); string prefab = PickCarpetAsset(biome, r); // Ассет.
                    float scale; // Масштаб по типу.
                    if (prefab.StartsWith("Mushroom")) scale = Mathf.Lerp(0.65f, 1.15f, VRand());
                    else if (prefab.StartsWith("Fern")) scale = Mathf.Lerp(0.85f, 1.62f, VRand());
                    else if (prefab.StartsWith("Coral")) scale = Mathf.Lerp(0.85f, 1.52f, VRand());
                    else if (prefab == "GlowBush_01") scale = Mathf.Lerp(0.85f, 1.60f, VRand());
                    else if (prefab == "RockBoulder_01") scale = Mathf.Lerp(0.66f, 1.46f, VRand());
                    else if (prefab == "RockShard_01") scale = Mathf.Lerp(0.70f, 1.48f, VRand());
                    else if (prefab == "PebbleCluster_01") scale = Mathf.Lerp(0.82f, 1.85f, VRand());
                    else if (prefab == "CrystalSprout_01") scale = Mathf.Lerp(0.78f, 1.60f, VRand());
                    else if (prefab == "RustPipe_01") scale = Mathf.Lerp(0.82f, 1.30f, VRand());
                    else if (prefab == "FallenTower_01") scale = Mathf.Lerp(0.72f, 1.10f, VRand());
                    else if (prefab == "ConcreteSlab_01") scale = Mathf.Lerp(0.82f, 1.32f, VRand());
                    else if (prefab == "OldContainer_01") scale = Mathf.Lerp(0.80f, 1.05f, VRand());
                    else scale = Mathf.Lerp(0.85f, 1.18f, VRand()); // Маячок.
                    // Префикс имени по типу (не пересекается со старыми счётчиками тестов).
                    string prefix = CarpetPrefix(prefab);
                    int seed = VistaCarpetCount + 1; // Детерминированный вариант.
                    if (SpawnCarpet(prefab, prefix, p, VRand() * 360f, scale, seed) != null) VistaMark(p.x, p.z); // Спавн+метка.
                }
            }
            // --- Поля вокруг трассы (дальше от дороги, реже): флора/камни/кристаллы/хлам ---
            for (float s = 24f; s < L - 24f; s += 25f)
            {
                if (NearCheckpointArc(s, 10f) || Planet.IsBridgeAt(s)) continue; // Пропуски.
                for (int sideI = -1; sideI <= 1; sideI += 2)
                {
                    float lat = sideI * Mathf.Lerp(40f, 118f, VRand()); // 40–118 м от оси.
                    Vector3 p = Planet.RoutePointAt(s + (VRand() - 0.5f) * 18f, lat); // Точка.
                    if (Planet.IsNearRoute(p.x, p.z, 10.4f)) continue; // Вне полотна (на случай изгиба трассы).
                    if (!VistaPlaceOk(p.x, p.z, 3.6f, 0.90f)) continue; // Свободно/пологий склон.
                    PlanetTerrain.BiomeType biome = Planet.BiomeTypeAt(s); float r = VRand(); string prefab; // Биом/ассет.
                    float rr = r * 0.86f + VRand() * 0.14f; // Немного иная выборка для полей.
                    prefab = PickCarpetAsset(biome, rr); if (prefab == "BlinkBeacon_01" || prefab == "OldContainer_01" || prefab == "FallenTower_01") prefab = VRand() < 0.5f ? "RockBoulder_01" : "Fern_01"; // Крупный хлам — ближе к дороге.
                    float scale = prefab.StartsWith("Mushroom") ? Mathf.Lerp(0.65f, 1.15f, VRand()) : (prefab.StartsWith("Fern") ? Mathf.Lerp(0.90f, 1.55f, VRand()) : Mathf.Lerp(0.75f, 1.35f, VRand())); // Масштаб.
                    string prefix = CarpetPrefix(prefab);
                    if (SpawnCarpet(prefab, prefix, p, VRand() * 360f, scale, VistaCarpetCount + 1) != null) VistaMark(p.x, p.z); // Спавн.
                }
            }
        }
    }
}
