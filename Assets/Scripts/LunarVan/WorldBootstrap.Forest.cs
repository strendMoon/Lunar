using System.Collections.Generic; // List.
using UnityEngine; // Vector2, Vector3, Mathf, Transform, PrimitiveType.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.09: живая карта — рощи больших инопланетных деревьев (долина, подножие и склоны Горы), смотровые площадки на внешних
    /// обрывах серпантина и кластеры ресурсов строго вокруг точек интереса (обломки зондов, маяки, смотровые площадки, корни рощ).
    /// Все деревья и крупные валуны получают твёрдые капсульные коллайдеры на слое Prop — игрок и броневик не проходят сквозь них.
    /// Полотно дороги-серпантина, полка и обочины (радиус ~23–25 м от оси) остаются свободными от стволов.
    /// </summary>
    public partial class WorldBootstrap
    {
        // ——— Публичные структуры/статистика v1.09 (для тестов и лога) ———
        public struct GroveSite { public Vector3 Center; public float Radius; public float Clearing; public int RingTrees; public float S; public float Lateral; public int Zone; } // Роща: центр (X,Y,Z), радиус, поляна у корней, деревья по кольцу.
        public struct OverlookSite { public float S; public float Side; public float RoadY; public float DeckY; public Vector3 Center; public Vector3 PileCenter; public float PileRadius; public float Radius; } // Смотровая площадка: дуга, внешняя сторона, настил, центр кучи ресурсов.
        public struct ResourceClusterInfo { public string Kind; public Vector3 Center; public float Radius; public int Count; } // Кластер ресурсов: тип, центр, радиус, число предметов.

        public int GroveCount => _groveSites.Count; // Число рощ.
        public int OverlookCount => _overlookSites.Count; // Число смотровых площадок.
        public int ForestValleyTreeCount { get; private set; } // Деревья долины/подножия из новых поясов.
        public int ForestMountainTreeCount { get; private set; } // Деревья на склонах Горы из новых поясов.
        public int GroveTreeCount { get; private set; } // Деревья в рощах (включая патриархов).
        public int TreeSolidCount { get; private set; } // Деревья с твёрдым капсульным коллайдером (подсчёт при расстановке).
        public int RoadsidePickupCount { get; private set; } // Одиночные находки вдоль дороги (лента + друзы).
        public int RoadsideSingleCount { get; private set; } // Одиночные находки ленты вдоль дороги (шаг 112 м вместо 30 м).
        public int RoadsideCrystalCount { get; private set; } // Одиночные друзы кристаллов вдоль дороги (шаг 240 м вместо 64 м).
        public int ResourceClusterPickupCount { get; private set; } // Ресурсы в кластерах у POI.
        public int ResourceClusterCount => _resourceClusters.Count; // Число кластеров.
        public IReadOnlyList<GroveSite> Groves => _groveSites; // Все рощи.
        public IReadOnlyList<OverlookSite> Overlooks => _overlookSites; // Все смотровые площадки.
        public IReadOnlyList<ResourceClusterInfo> ResourceClusters => _resourceClusters; // Все кластеры ресурсов.

        readonly List<GroveSite> _groveSites = new List<GroveSite>(); // Рощи (центры/радиусы).
        readonly List<OverlookSite> _overlookSites = new List<OverlookSite>(); // Смотровые площадки серпантина.
        readonly List<ResourceClusterInfo> _resourceClusters = new List<ResourceClusterInfo>(); // Кластеры ресурсов у POI.

        // ——— Общие проверки v1.09 ———
        float ForestSlope(float x, float z)
        {
            const float e = 2.4f; // Шаг градиента, м.
            float sx = (Planet.SurfaceHeight(x + e, z) - Planet.SurfaceHeight(x - e, z)) / (2f * e); // Уклон по X.
            float sz = (Planet.SurfaceHeight(x, z + e) - Planet.SurfaceHeight(x, z - e)) / (2f * e); // Уклон по Z.
            return Mathf.Sqrt(sx * sx + sz * sz); // Крутизна (0 — плоско).
        }

        // Точка в зоне смотровой площадки (настил + перила + запас), в плане.
        bool NearOverlookXZ(float x, float z, float margin)
        {
            for (int i = 0; i < _overlookSites.Count; i++) // По площадкам.
            {
                Vector3 c = _overlookSites[i].Center; float dx = x - c.x, dz = z - c.z, rr = _overlookSites[i].Radius + margin;
                if (dx * dx + dz * dz < rr * rr) return true; // Внутри.
            }
            return false; // Свободно.
        }

        // Дуга s попадает в зону смотровой площадки (с запасом по вдоль трассы).
        bool NearOverlookArc(float s, float halfLen)
        {
            for (int i = 0; i < _overlookSites.Count; i++) if (Mathf.Abs(_overlookSites[i].S - s) < halfLen) return true; // Рядом.
            return false; // Свободно.
        }

        // Точка в поляне у корней рощи (там лежат кластеры ресурсов — деревья/декор её не занимают).
        bool InGroveClearing(float x, float z, float extra)
        {
            for (int i = 0; i < _groveSites.Count; i++) // По рощам.
            {
                Vector3 c = _groveSites[i].Center; float dx = x - c.x, dz = z - c.z, rr = _groveSites[i].Clearing + extra;
                if (dx * dx + dz * dz < rr * rr) return true; // Внутри поляны.
            }
            return false; // Свободно.
        }

        // Свободна ли точка для нового дерева леса: вне полотна/полки/обочин, вне площадок POI и смотровых площадок, не на вершине-площадке.
        bool ForestTreeSpotOk(float x, float z, float minRoute, float spacing)
        {
            if (NearOverlookXZ(x, z, 1.5f)) return false; // Не на смотровой площадке.
            int last = Planet.RoutePoints.Length - 1; Vector3 end = Planet.RoutePoints[last]; // Финишная точка.
            float dx = x - end.x, dz = z - end.z; if (dx * dx + dz * dz < (PlanetTerrain.SummitFlatRadius + 16f) * (PlanetTerrain.SummitFlatRadius + 16f)) return false; // Взлётная площадка на вершине свободна.
            return DressSpotOk(x, z, minRoute, 0.95f, spacing); // Внутри карты, не у дороги, не на крутом склоне, не слипается с уже поставленным.
        }

        // =====================================================================================
        // 1. Смотровые площадки серпантина (внешняя сторона над обрывом): настил, перила, столбы, маячок, место под кучу ресурсов.
        // =====================================================================================
        void BuildMountainOverlooks()
        {
            _overlookSites.Clear(); // Сброс (пересборка мира).
            float L = Planet.RouteActualLength; float climb = Planet.ClimbStartArc; // Дуги.
            float[] fracs = { 0.11f, 0.28f, 0.46f, 0.64f, 0.81f }; // Равномерное распределение по серпантину (5 площадок).
            for (int k = 0; k < fracs.Length; k++) // По целевым дугам.
            {
                float target = climb + (L - climb) * fracs[k]; // Желаемая дуга.
                float bestS = -1f, bestScore = -1e9f, bestDrop = 0f, bestOuter = 0f; // Лучший кандидат.
                for (int pass = 0; pass < 2 && bestS < 0f; pass++) // Сначала строгие условия, затем мягче.
                {
                    float minDrop = pass == 0 ? 6f : 2.5f; float maxTurn = pass == 0 ? 13f : 22f; // Пороги.
                    float sFrom = Mathf.Max(climb + 72f, target - 220f), sTo = Mathf.Min(L - 300f, target + 220f); // Окно поиска.
                    for (float s = sFrom; s <= sTo; s += 8f) // Шаг 8 м.
                    {
                        if (NearCheckpointArc(s, 70f) || Planet.IsBridgeAt(s) || Planet.NearBridgeCenter(s, 55f)) continue; // Не у чекпоинтов/мостов.
                        bool clash = false; for (int i = 0; i < _overlookSites.Count; i++) if (Mathf.Abs(_overlookSites[i].S - s) < 360f) { clash = true; break; } if (clash) continue; // Не ближе 360 м к другой площадке.
                        Vector3 p = Planet.RouteWorldAt(s); Vector3 right = RoadRightAt(s); // Точка и «вправо».
                        Vector3 toCenter = new Vector3(PlanetTerrain.MountainCenter.x - p.x, 0f, PlanetTerrain.MountainCenter.y - p.z); // К центру горы.
                        float outer = Vector3.Dot(right, toCenter) >= 0f ? -1f : 1f; // Внешняя сторона — от центра горы (к обрыву/долине).
                        float turn = Vector3.Angle(RoadForwardAt(Mathf.Max(1f, s - 18f)), RoadForwardAt(Mathf.Min(L - 1f, s + 18f))); // Изгиб дороги рядом.
                        if (turn > maxTurn) continue; // Не внутри крутого виража (там стоят отбойники).
                        Vector3 beyond = p + right * (outer * (PlanetTerrain.RoadShelfHalfWidth + 17f)); // Точка далеко за внешней кромкой.
                        float drop = p.y - Planet.SurfaceHeight(beyond.x, beyond.z); // Перепад вниз за кромкой (обрыв).
                        if (drop < minDrop) continue; // Недостаточно высокий обрыв для обзора.
                        float score = Mathf.Min(drop, 24f) * 0.55f - turn * 1.6f - Mathf.Abs(s - target) * 0.025f - pass * 3f; // Чем выше обрыв, ровнее дорога и ближе к цели — тем лучше.
                        if (score > bestScore) { bestScore = score; bestS = s; bestDrop = drop; bestOuter = outer; } // Запоминаем.
                    }
                }
                if (bestS < 0f) continue; // Нет подходящего места.
                Vector3 rp = Planet.RouteWorldAt(bestS); Vector3 rightV = RoadRightAt(bestS); // Точка дороги.
                Vector3 c = rp + rightV * (bestOuter * 14.9f); // Центр настила (XZ).
                Vector3 pile = rp + rightV * (bestOuter * 14.4f) + RoadForwardAt(bestS) * 2.4f; // Центр кучи ресурсов на настиле.
                _overlookSites.Add(new OverlookSite { S = bestS, Side = bestOuter, RoadY = rp.y, DeckY = rp.y + 0.15f, Center = new Vector3(c.x, rp.y + 0.15f, c.z), PileCenter = new Vector3(pile.x, rp.y + 0.15f, pile.z), PileRadius = 2.6f, Radius = 11.6f }); // Регистрируем.
            }
            if (_overlookSites.Count == 0) return; // Нет площадок.
            // --- Материалы (общие с отбойниками/маяками — единый стиль бетон/камень/жёлтая полоса/янтарь) ---
            Material concrete = RuntimeKit.Lit("GuardrailConcrete", new Color(0.46f, 0.45f, 0.42f), 0.05f, 0.24f); // Серый бетон.
            Material stone = RuntimeKit.Lit("GuardrailStone", new Color(0.34f, 0.33f, 0.36f), 0.08f, 0.22f); // Тёмный камень.
            Material stripe = RuntimeKit.Lit("GuardrailStripe", new Color(0.90f, 0.66f, 0.20f), 0.15f, 0.30f, new Color(0.30f, 0.18f, 0.04f)); // Жёлтая предупреждающая полоса.
            Material lampMat = RuntimeKit.Lit("GuardrailLamp", new Color(1f, 0.62f, 0.25f), 0f, 0.30f, new Color(1.3f, 0.62f, 0.18f)); // Янтарный габаритный огонёк.
            Material metal = RuntimeKit.Lit("OverlookMetal", new Color(0.28f, 0.30f, 0.34f), 0.5f, 0.35f); // Металл стоек/табло.
            Material dark = RuntimeKit.Lit("OverlookDark", new Color(0.10f, 0.11f, 0.13f), 0.2f, 0.25f); // Тёмное основание.
            Material panel = RuntimeKit.Lit("CheckpointPanel", new Color(0.30f, 0.70f, 0.88f), 0f, 0.2f, new Color(0.3f, 0.85f, 1.15f)); // Светящаяся панель (общий материал с чекпоинтами).
            Transform root = RuntimeKit.Child("MountainOverlooks", _worldRoot, Vector3.zero); // Контейнер площадок.
            for (int k = 0; k < _overlookSites.Count; k++) // Строим каждую площадку.
            {
                OverlookSite site = _overlookSites[k]; float side = site.Side; // Данные площадки.
                Vector3 rp = Planet.RouteWorldAt(site.S); Vector3 fwd = RoadForwardAt(site.S), right = RoadRightAt(site.S); // Оси дороги.
                Transform frame = RuntimeKit.Child($"Overlook_{k + 1}", root, rp, Quaternion.LookRotation(fwd, Vector3.up)); // Фрейм: +X — вправо от дороги, +Z — вперёд.
                const float deckW = 11.7f, deckL = 16.2f; float cx = side * (9.05f + deckW * 0.5f); float outerX = side * (9.05f + deckW); // Габариты настила (от кромки полки 9,05 м наружу до 20,75 м).
                // Настил: слой Step (по нему ходит игрок — TrySnapToGround видит Terrain|Step; коллайдер твёрдый, броневик упирается в бортик).
                RuntimeKit.Primitive(PrimitiveType.Cube, "Deck", frame, new Vector3(cx, 0f, 0f), new Vector3(deckW, 0.30f, deckL), concrete, Layers.Step, true, 0.22f); // Плита настила (верх +0,15 м от дороги).
                RuntimeKit.Primitive(PrimitiveType.Cube, "DeckEdge", frame, new Vector3(outerX, 0.02f, 0f), new Vector3(0.42f, 0.40f, deckL + 0.25f), stone, Layers.Prop, false, 0.24f); // Тёмный торец настила.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DeckStripe", frame, new Vector3(outerX - side * 1.1f, 0.158f, 0f), new Vector3(0.22f, 0.02f, deckL - 1.6f), stripe, Layers.Prop, false, 0.30f); // Жёлтая полоса вдоль внешнего края.
                RuntimeKit.Primitive(PrimitiveType.Cube, "DeckStripeInner", frame, new Vector3(side * 9.75f, 0.158f, 0f), new Vector3(0.20f, 0.02f, deckL - 1.6f), stripe, Layers.Prop, false, 0.30f); // Жёлтая полоса у входа с полки.
                // Опорные колонны под внешним краем (до грунта склона).
                for (int p = -1; p <= 1; p++) // Три колонны по длине.
                {
                    Vector3 local = new Vector3(outerX - side * 1.25f, 0f, p * 5.6f); Vector3 world = frame.TransformPoint(local); // Мировая точка колонны.
                    float ground = Planet.SurfaceHeight(world.x, world.z); float h = (rp.y - 0.15f) - ground; // Высота от грунта до низа настила.
                    if (h < 0.4f) continue; // Настил почти на грунте — колонна не нужна.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Pillar" + (p + 1), frame, new Vector3(local.x, -0.15f - h * 0.5f, local.z), new Vector3(0.56f, h, 0.56f), p == 0 ? stone : concrete, Layers.Prop, true, 0.24f); // Колонна (твёрдая, с коллайдером).
                }
                // Перила: внешний край (5 секций) + два торца (по 4 секции) — камень/бетон с жёлтым пояском; коллайдеры на Prop.
                float railTop = 0.15f + 1.02f; // Верх перил.
                for (int b = 0; b < 5; b++) // Внешний борт вдоль дороги.
                {
                    float z = -deckL * 0.5f + (b + 0.5f) * (deckL / 5f); Material m = (b % 2 == 0) ? concrete : stone; // Позиция/материал.
                    RuntimeKit.Primitive(PrimitiveType.Cube, "RailOuter" + b, frame, new Vector3(outerX + side * 0.02f, 0.65f, z), new Vector3(0.36f, 1.0f, deckL / 5f - 0.05f), m, Layers.Prop, true, 0.24f); // Блок перил (коллайдер).
                    RuntimeKit.Primitive(PrimitiveType.Cube, "RailCap" + b, frame, new Vector3(outerX + side * 0.02f, railTop + 0.03f, z), new Vector3(0.44f, 0.08f, deckL / 5f - 0.05f), stripe, Layers.Prop, false, 0.30f); // Жёлтый гребень.
                }
                for (int e = -1; e <= 1; e += 2) // Два торца (z = ±8,1).
                {
                    for (int b = 0; b < 4; b++) // По 4 секции на торец.
                    {
                        float x = side * Mathf.Lerp(9.35f, 9.05f + deckW - 0.05f, (b + 0.5f) / 4f); Material m = (b % 2 == 0) ? stone : concrete; // Позиция/материал.
                        RuntimeKit.Primitive(PrimitiveType.Cube, "RailEnd" + (e > 0 ? "F" : "B") + b, frame, new Vector3(x, 0.65f, e * (deckL * 0.5f + 0.02f)), new Vector3((deckW - 0.5f) / 4f - 0.05f, 1.0f, 0.34f), m, Layers.Prop, true, 0.24f); // Блок перил (коллайдер).
                        RuntimeKit.Primitive(PrimitiveType.Cube, "RailEndCap" + (e > 0 ? "F" : "B") + b, frame, new Vector3(x, railTop + 0.03f, e * (deckL * 0.5f + 0.02f)), new Vector3((deckW - 0.5f) / 4f - 0.05f, 0.08f, 0.42f), stripe, Layers.Prop, false, 0.30f); // Жёлтый гребень.
                    }
                }
                // Угловые столбы с янтарными огоньками (маячки площадки) — 4 шт.
                float[] postX = { side * 9.5f, outerX + side * 0.02f, side * 9.5f, outerX + side * 0.02f }; float[] postZ = { -deckL * 0.5f - 0.02f, -deckL * 0.5f - 0.02f, deckL * 0.5f + 0.02f, deckL * 0.5f + 0.02f }; // Углы.
                for (int q = 0; q < 4; q++) // По углам.
                {
                    RuntimeKit.Primitive(PrimitiveType.Cube, "Post" + q, frame, new Vector3(postX[q], 1.42f, postZ[q]), new Vector3(0.34f, 0.66f, 0.34f), metal, Layers.Prop, true, 0.34f); // Столб.
                    RuntimeKit.Primitive(PrimitiveType.Sphere, "PostLamp" + q, frame, new Vector3(postX[q], 1.86f, postZ[q]), new Vector3(0.28f, 0.28f, 0.28f), lampMat, Layers.Prop, false, 0.4f); // Янтарный огонёк.
                }
                // Информационная стойка у входа и грузовой ящик у внешнего борта (визуальные ориентиры POI).
                RuntimeKit.Primitive(PrimitiveType.Cylinder, "InfoBase", frame, new Vector3(side * 10.3f, 0.45f, -5.6f), new Vector3(0.55f, 0.30f, 0.55f), dark, Layers.Prop, false, 0.25f); // Основание стойки.
                RuntimeKit.Primitive(PrimitiveType.Cube, "InfoBoard", frame, new Vector3(side * 10.3f, 1.24f, -5.6f), new Vector3(1.15f, 0.78f, 0.10f), dark, Layers.Prop, false, 0.3f, new Vector3(-18f, side * -28f, 0f)); // Табло с видом на долину.
                RuntimeKit.Primitive(PrimitiveType.Cube, "InfoGlow", frame, new Vector3(side * 10.3f, 1.24f, -5.66f), new Vector3(0.92f, 0.54f, 0.04f), panel, Layers.Prop, false, 0.3f, new Vector3(-18f, side * -28f, 0f)); // Светящаяся панель.
                RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrate", frame, new Vector3(outerX - side * 1.35f, 0.58f, -4.2f), new Vector3(0.95f, 0.86f, 1.25f), concrete, Layers.Prop, true, 0.22f, new Vector3(0f, side * 12f, 0f)); // Грузовой ящик (коллайдер).
                RuntimeKit.Primitive(PrimitiveType.Cube, "CargoCrateHazard", frame, new Vector3(outerX - side * 1.35f, 0.58f, -4.2f), new Vector3(0.97f, 0.16f, 1.27f), stripe, Layers.Prop, false, 0.3f, new Vector3(0f, side * 12f, 0f)); // Жёлтая полоса ящика.
                RuntimeKit.Primitive(PrimitiveType.Sphere, "CrateLamp", frame, new Vector3(outerX - side * 1.35f, 1.14f, -4.2f), Vector3.one * 0.20f, lampMat, Layers.Prop, false, 0.4f); // Огонёк на ящике.
                AddDecorLight(frame, "OverlookLight", new Vector3(side * 13.5f, 2.6f, 0f), new Color(1f, 0.64f, 0.30f), 1.25f, 11f); // Мягкий тёплый свет площадки (High/Ultra).
                AssignRenderLayer(frame, Layers.LargeLandmarks); // v1.11: смотровая площадка — крупный объект (R_large = R_small × 1.7); блоки с коллайдерами остаются на Prop/Step.
                AddLodGroup(frame, 3.0f); // v1.11: LODGroup для настила/перил (упрощение на средних дистанциях).
            }
            Debug.Log($"[LunarVan] Mountain overlooks (v1.09): count={_overlookSites.Count}, arcs=[{OverlookArcsText()}], time=built"); // Лог.
        }

        string OverlookArcsText() { string t = ""; for (int i = 0; i < _overlookSites.Count; i++) t += (i > 0 ? "," : "") + _overlookSites[i].S.ToString("F0"); return t; } // Строка дуг для лога.

        // =====================================================================================
        // 2. Генерация мест под большие рощи (долина → подножие → склоны Горы) до спавна ресурсов/декора.
        // =====================================================================================
        bool GroveCandidateOk(float x, float z, float minRoad, float maxSlope, float minH, float maxH, float groveRad, out float slope)
        {
            slope = 0f; // Результат.
            if (x < PlanetTerrain.TerrainXMin + 235f || x > PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 235f || z < PlanetTerrain.TerrainZMin + 235f || z > PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 235f) return false; // Внутри карты.
            if (Planet.DistanceToRoute(new Vector3(x, 0f, z)) < minRoad + groveRad * 0.5f) return false; // Не наезжаем ни на одну петлю трассы.
            IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; // Боковые POI.
            for (int i = 0; i < pois.Count; i++) if (Vector2.Distance(new Vector2(x, z), pois[i].XZ) < pois[i].Radius + groveRad + 16f) return false; // Не на площадке POI.
            for (int i = 0; i < _checkpointPos.Count; i++) { Vector3 c = _checkpointPos[i]; if (Vector2.Distance(new Vector2(x, z), new Vector2(c.x, c.z)) < groveRad + 30f) return false; } // Не у чекпоинта/почтомата.
            for (int i = 0; i < _overlookSites.Count; i++) { Vector3 c = _overlookSites[i].Center; if (Vector2.Distance(new Vector2(x, z), new Vector2(c.x, c.z)) < groveRad + 26f) return false; } // Не у смотровой площадки.
            for (int i = 0; i < _groveSites.Count; i++) { Vector3 c = _groveSites[i].Center; if (Vector2.Distance(new Vector2(x, z), new Vector2(c.x, c.z)) < groveRad + _groveSites[i].Radius + 36f) return false; } // Не слипается с другой рощей.
            float h = Planet.SurfaceHeight(x, z); if (h < minH || h > maxH) return false; // Высота в допустимых пределах.
            slope = ForestSlope(x, z); if (slope > maxSlope) return false; // Не слишком крутой склон.
            return true; // Свободно.
        }

        void GenerateGroveSites()
        {
            _groveSites.Clear(); // Сброс (пересборка мира).
            float L = Planet.RouteActualLength; float climb = Planet.ClimbStartArc; // Дуги.
            uint st = (uint)(CurrentSeed * 2654435761u + 0x5BD1u); if (st == 0) st = 1; // Детерминированный ГПСЧ.
            // --- A) 5 рощ в долине (по обе стороны трассы, в 50–120 м от оси) ---
            for (int g = 0; g < 5; g++)
            {
                float baseS = Mathf.Lerp(390f, climb - 380f, g / 4f); // Равномерно по долине.
                GroveSite best = new GroveSite(); float bestSlope = 9f; bool found = false; // Лучший (самый ровный) кандидат.
                for (int att = 0; att < 64; att++)
                {
                    int sd = ((att % 2 == 0) ? 1 : -1) * ((g % 2 == 0) ? 1 : -1); // Чередуем стороны.
                    float s = Mathf.Clamp(baseS + (LunarMath.Next01(ref st) - 0.5f) * 420f, 210f, climb - 250f); // Дуга.
                    float latMag = Mathf.Lerp(54f, 120f, LunarMath.Next01(ref st)); float rad = Mathf.Lerp(21f, 28f, LunarMath.Next01(ref st)); // Смещение и радиус.
                    Vector3 p = Planet.RoutePointAt(s, sd * latMag); // Точка в плане.
                    if (!GroveCandidateOk(p.x, p.z, 42f, 0.62f, -8f, 48f, rad, out float slope)) continue; // Проверки.
                    if (slope >= bestSlope) continue; // Ищем самый ровный.
                    bestSlope = slope; best = new GroveSite { Center = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z), p.z), Radius = rad, Clearing = 5.2f, RingTrees = 7, S = s, Lateral = sd * latMag, Zone = 0 }; found = true; // Запоминаем.
                }
                if (found) _groveSites.Add(best); // Приняли.
            }
            // --- B) 1 роща у подножия Горы ---
            {
                float baseS = climb - 120f; GroveSite best = new GroveSite(); float bestSlope = 9f; bool found = false; // Кандидат.
                for (int att = 0; att < 64; att++)
                {
                    int sd = (att % 2 == 0) ? 1 : -1; float s = Mathf.Clamp(baseS + (LunarMath.Next01(ref st) - 0.5f) * 280f, climb - 300f, climb + 150f); // У подножия.
                    float latMag = Mathf.Lerp(52f, 104f, LunarMath.Next01(ref st)); float rad = Mathf.Lerp(21f, 27f, LunarMath.Next01(ref st)); // Смещение/радиус.
                    Vector3 p = Planet.RoutePointAt(s, sd * latMag); // Точка.
                    if (Vector2.Distance(new Vector2(p.x, p.z), PlanetTerrain.MountainCenter) > PlanetTerrain.MountainBaseRadius * 1.05f) continue; // Именно у подножия (в пределах горы).
                    if (!GroveCandidateOk(p.x, p.z, 42f, 0.65f, -5f, 90f, rad, out float slope)) continue; // Проверки.
                    if (slope >= bestSlope) continue; // Самый ровный.
                    bestSlope = slope; best = new GroveSite { Center = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z), p.z), Radius = rad, Clearing = 5.2f, RingTrees = 7, S = s, Lateral = sd * latMag, Zone = 1 }; found = true; // Запоминаем.
                }
                if (found) _groveSites.Add(best); // Приняли.
            }
            // --- C) 4 рощи на склонах Горы (вдоль серпантина, в 34–70 м от оси, на разных высотах) ---
            for (int k = 0; k < 4; k++)
            {
                float baseS = climb + Mathf.Lerp(420f, (L - climb) - 620f, k / 3f); // От нижних склонов к предвершине.
                GroveSite best = new GroveSite(); float bestSlope = 9f; bool found = false; // Кандидат.
                for (int att = 0; att < 260; att++) // v1.13: больше попыток — ищем полки среди крутых скал.
                {
                    int sd = ((att % 2 == 0) ? 1 : -1) * ((k % 2 == 0) ? 1 : -1); // Стороны.
                    float s = Mathf.Clamp(baseS + (LunarMath.Next01(ref st) - 0.5f) * 360f, climb + 240f, L - 420f); // Дуга.
                    float latMag = Mathf.Lerp(22f, 48f, LunarMath.Next01(ref st)); float rad = Mathf.Lerp(17f, 24f, LunarMath.Next01(ref st)); // v1.13: рощи на скальных полках у кромки серпантина (за откосом 14,4 м).
                    Vector3 p = Planet.RoutePointAt(s, sd * latMag); // Точка.
                    if (Vector2.Distance(new Vector2(p.x, p.z), PlanetTerrain.MountainCenter) > PlanetTerrain.MountainBaseRadius * 0.94f) continue; // На склоне горы, не у подошвы.
                    if (!GroveCandidateOk(p.x, p.z, 15f, 2.2f, 10f, 2300f, rad, out float slope)) continue; // v1.13: допускаем крутые скальные полки колоссального массива.
                    if (slope >= bestSlope) continue; // Самый ровный.
                    bestSlope = slope; best = new GroveSite { Center = new Vector3(p.x, Planet.SurfaceHeight(p.x, p.z), p.z), Radius = rad, Clearing = 5.2f, RingTrees = 7, S = s, Lateral = sd * latMag, Zone = 2 }; found = true; // Запоминаем.
                }
                if (found) _groveSites.Add(best); // Приняли.
            }
            Debug.Log($"[LunarVan] Grove sites (v1.09): count={_groveSites.Count} (valley={ZoneCount(0)}, foothill={ZoneCount(1)}, mountain={ZoneCount(2)})"); // Лог.
        }

        int ZoneCount(int zone) { int c = 0; for (int i = 0; i < _groveSites.Count; i++) if (_groveSites[i].Zone == zone) c++; return c; } // Число рощ в зоне.

        // Короткая сводка кластеров по типам для лога («k=v, ...»).
        public string ClusterSummary()
        {
            List<string> kinds = new List<string>(); List<int> items = new List<int>(); List<int> counts = new List<int>(); // Тип → предметов/кластеров.
            for (int i = 0; i < _resourceClusters.Count; i++)
            {
                ResourceClusterInfo c = _resourceClusters[i]; int k = kinds.IndexOf(c.Kind); // Ищем тип.
                if (k < 0) { kinds.Add(c.Kind); items.Add(c.Count); counts.Add(1); } else { items[k] += c.Count; counts[k]++; } // Накапливаем.
            }
            string t = ""; for (int k = 0; k < kinds.Count; k++) t += (k > 0 ? ", " : "") + kinds[k] + ":" + counts[k] + "x/" + items[k]; return t; // Строка.
        }

        // =====================================================================================
        // 3. Расстановка рощ (патриарх в центре + кольцо деревьев + валуны/кусты) — вызывается из BuildWorldDressing ПЕРВОЙ.
        // =====================================================================================
        void DressGroves()
        {
            GroveTreeCount = 0; // Сброс счётчика.
            for (int g = 0; g < _groveSites.Count; g++) // По рощам.
            {
                GroveSite site = _groveSites[g]; Vector3 c = site.Center; // Центр.
                uint st = (uint)(CurrentSeed * 7919u + (uint)(g + 1) * 104729u + 17u); if (st == 0) st = 1; // Свой детерминированный сид рощи.
                DressMark(c.x, c.z); // Центр занят (поляна у корней: декор не ставим ближе 5,2 м).
                // Патриарх рощи — большое дерево с мощным стволом (капсульный коллайдер), вокруг корней — кластер ресурсов.
                DressTree(DressGround(c.x, c.z), 2.20f + LunarMath.Next01(ref st) * 0.40f); GroveTreeCount++; // Патриарх.
                int placed = 0, tries = 0; float a0 = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Кольцо деревьев.
                while (placed < site.RingTrees && tries++ < 260) // Пока не набрали кольцо.
                {
                    float ang = a0 + placed * 2.3999632f + (LunarMath.Next01(ref st) - 0.5f) * 0.55f; // Золотой угол + разброс.
                    float rad = Mathf.Lerp(Mathf.Max(7.8f, site.Radius * 0.36f), site.Radius * 0.98f, Mathf.Sqrt(LunarMath.Next01(ref st))); // От поляны к краю рощи.
                    float x = c.x + Mathf.Cos(ang) * rad, z = c.z + Mathf.Sin(ang) * rad; // Точка.
                    if (!ForestTreeSpotOk(x, z, 25.0f, 5.2f)) continue; // Вне дороги/площадок/крутых склонов, с зазором к другим деревьям.
                    if (InGroveClearing(x, z, -0.6f)) continue; // Не лезем в поляну у корней (там ресурсы).
                    DressTree(DressGround(x, z), Mathf.Lerp(0.95f, 1.80f, LunarMath.Next01(ref st))); DressMark(x, z); placed++; GroveTreeCount++; // Дерево кольца.
                }
                // Пара крупных валунов и кустов по внешнему краю рощи (валуны — с твёрдым капсульным коллайдером).
                for (int k = 0; k < 3; k++) // 3 валуна.
                {
                    float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f, rad = site.Radius * Mathf.Lerp(0.82f, 1.08f, LunarMath.Next01(ref st)); // Точка на краю.
                    float x = c.x + Mathf.Cos(ang) * rad, z = c.z + Mathf.Sin(ang) * rad; // Координаты.
                    if (!ForestTreeSpotOk(x, z, 25.5f, 4.8f)) continue; // Свободно.
                    DressRock(DressGround(x, z), Mathf.Lerp(1.25f, 2.35f, LunarMath.Next01(ref st)), (k + g) % 3); DressMark(x, z); // Валун.
                }
                for (int k = 0; k < 5; k++) // 5 кустов.
                {
                    float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f, rad = site.Radius * Mathf.Lerp(0.55f, 1.02f, LunarMath.Next01(ref st)); // Точка.
                    float x = c.x + Mathf.Cos(ang) * rad, z = c.z + Mathf.Sin(ang) * rad; // Координаты.
                    if (!DressSpotOk(x, z, 24.5f, 0.95f, 3.2f)) continue; // Свободно.
                    DressBush(DressGround(x, z), Mathf.Lerp(0.65f, 1.35f, LunarMath.Next01(ref st))); DressMark(x, z); // Куст.
                }
            }
        }

        // =====================================================================================
        // 4. Дополнительные пояса деревьев: густая долина + подножие (вдоль трассы) и склоны Горы (вдоль серпантина и по радиусу).
        // =====================================================================================
        void DressForestBelts(float L)
        {
            ForestValleyTreeCount = 0; ForestMountainTreeCount = 0; // Сброс.
            float climb = Planet.ClimbStartArc; // Подножие.
            uint st = (uint)(CurrentSeed * 40503u + 977u); if (st == 0) st = 1; // Детерминированный ГПСЧ.
            // --- A) Долина и подножие: 38 деревьев в полосе 25,5–130 м от дороги (ближе к дороге — плотнее) ---
            int placed = 0, tries = 0; // Счётчики.
            while (placed < 34 && tries++ < 3000)
            {
                float s = Mathf.Lerp(26f, climb + 190f, LunarMath.Next01(ref st)); // Вся долина + подножие.
                int side = LunarMath.Next01(ref st) < 0.5f ? -1 : 1; // Сторона.
                float latMag = 25.5f + 104.5f * Mathf.Pow(LunarMath.Next01(ref st), 1.55f); // Ближе к дороге плотнее.
                Vector3 p = Planet.RoutePointAt(s, side * latMag); // Точка в плане.
                if (!ForestTreeSpotOk(p.x, p.z, 25.5f, 6.0f)) continue; // Свободно, не на полке/обочине.
                DressTree(DressGround(p.x, p.z), Mathf.Lerp(0.95f, 2.05f, LunarMath.Next01(ref st))); DressMark(p.x, p.z); placed++; ForestValleyTreeCount++; // Дерево.
            }
            // --- B) Склоны Горы вдоль серпантина: 62 дерева в полосе 25–125 м от оси (полотно/полка/обочина свободны) ---
            placed = 0; tries = 0; // Сброс.
            while (placed < 56 && tries++ < 5000)
            {
                float s = Mathf.Lerp(climb + 16f, L - 55f, LunarMath.Next01(ref st)); // По всему серпантину.
                int side = LunarMath.Next01(ref st) < 0.5f ? -1 : 1; // Сторона.
                float latMag = 25.0f + 100f * Mathf.Pow(LunarMath.Next01(ref st), 1.5f); // 25–125 м, ближе к дороге плотнее.
                Vector3 p = Planet.RoutePointAt(s, side * latMag); // Точка в плане.
                if (!ForestTreeSpotOk(p.x, p.z, 25.0f, 5.8f)) continue; // Свободно.
                DressTree(DressGround(p.x, p.z), Mathf.Lerp(0.95f, 1.95f, LunarMath.Next01(ref st))); DressMark(p.x, p.z); placed++; ForestMountainTreeCount++; // Дерево на склоне.
            }
            // --- C) Верхние и дальние склоны Горы (по радиусу от центра): 22 дерева на высотах 20–150 м ---
            placed = 0; tries = 0; // Сброс.
            while (placed < 18 && tries++ < 3000)
            {
                float ang = LunarMath.Next01(ref st) * Mathf.PI * 2f; // Азимут от центра горы.
                float u = Mathf.Lerp(0.52f, 0.985f, Mathf.Pow(LunarMath.Next01(ref st), 0.85f)); // Нормированный радиус (склоны).
                float x = PlanetTerrain.MountainCenter.x + Mathf.Cos(ang) * u * PlanetTerrain.MountainBaseRadius, z = PlanetTerrain.MountainCenter.y + Mathf.Sin(ang) * u * PlanetTerrain.MountainBaseRadius; // Точка.
                if (!ForestTreeSpotOk(x, z, 25.0f, 6.0f)) continue; // Свободно.
                float h = Planet.SurfaceHeight(x, z); if (h < 16f || h > 152f) continue; // Только склоны (не дно долины и не вершина).
                DressTree(DressGround(x, z), Mathf.Lerp(0.95f, 1.90f, LunarMath.Next01(ref st))); DressMark(x, z); placed++; ForestMountainTreeCount++; // Дерево.
            }
        }
    }
}
