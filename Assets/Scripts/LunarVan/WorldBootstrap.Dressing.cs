using System.Collections.Generic; // List.
using UnityEngine; // GameObject, Transform, Material, Renderer, Vector3, Quaternion, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Шаг 3 наполнения карты (v0.29-dev): генерация и расстановка сотен 3D-объектов по всей карте вокруг кратеров, вдоль каньонов
    /// и по сторонам маршрута (проезд свободен): острые инопланетные скалы и валуны, биолюминесцентные деревья/кристаллы/кусты
    /// с Emission, индустриальные ржавые опоры/трубы/маячки с тёплым янтарным светом и обломки у боковых лут-зон.
    /// Все материалы — общие URP Lit с enableInstancing (GPU Instancing), у каждого объекта — LODGroup и простые коллайдеры (без MeshCollider).
    /// </summary>
    public partial class WorldBootstrap
    {
        // Публичная статистика шага 3 (для тестов/лога).
        public int DressObjectCount { get; private set; } // Всего новых объектов.
        public int DressRockCount { get; private set; } // Скалы и валуны.
        public int DressTreeCount { get; private set; } // Биолюминесцентные деревья.
        public int DressCrystalCount { get; private set; } // Кристаллы.
        public int DressBushCount { get; private set; } // Кусты.
        public int DressIndustrialCount { get; private set; } // Опоры/трубы/маячки.
        public int DressDebrisCount { get; private set; } // Обломки у боковых лут-зон.
        public int DressLightCount { get; private set; } // Тёплые янтарные огни маячков.

        uint _dressState; // Детерминированный ГПСЧ расстановки.
        readonly List<Vector3> _dressPlaced = new List<Vector3>(); // Занятые точки (минимальные дистанции).
        Material _dRockDark, _dRockMid, _dRockWarm, _dRockPale, _dTrunk, _dLeafCyan, _dLeafViolet, _dLeafPink, _dGlowCyan, _dGlowViolet;
        Material _dBushTeal, _dBushViolet, _dRust, _dRustDark, _dMetal, _dConcrete, _dHazard, _dLampAmber;
        Material[] _dCrystals; // 4 цвета кристаллов (те же ключи, что у существующих кристальных полей — общий инстансинг).

        float DRand() => LunarMath.Next01(ref _dressState); // 0..1.

        // Создаёт общие материалы шага 3 (все URP Lit + GPU Instancing, emission для биолюминесценции и ламп).
        void DressInitMaterials()
        {
            _dRockDark = RuntimeKit.Lit("DressRockDark", new Color(0.15f, 0.13f, 0.22f), 0.15f, 0.24f); // Тёмный базальт.
            _dRockMid = RuntimeKit.Lit("DressRockMid", new Color(0.27f, 0.23f, 0.35f), 0.12f, 0.22f); // Сиреневатая порода.
            _dRockWarm = RuntimeKit.Lit("DressRockWarm", new Color(0.36f, 0.24f, 0.20f), 0.18f, 0.22f); // Ржаво-бурая порода.
            _dRockPale = RuntimeKit.Lit("DressRockPale", new Color(0.50f, 0.46f, 0.62f), 0.10f, 0.20f); // Светлые острые грани.
            _dTrunk = RuntimeKit.Lit("DressTrunk", new Color(0.14f, 0.15f, 0.22f), 0.05f, 0.25f); // Тёмные стволы деревьев.
            _dLeafCyan = RuntimeKit.Lit("DressLeafCyan", new Color(0.12f, 0.48f, 0.54f), 0.05f, 0.35f, new Color(0.10f, 0.55f, 0.65f)); // Бирюзовая светящаяся крона.
            _dLeafViolet = RuntimeKit.Lit("DressLeafViolet", new Color(0.34f, 0.22f, 0.62f), 0.05f, 0.35f, new Color(0.42f, 0.20f, 0.85f)); // Фиолетовая крона.
            _dLeafPink = RuntimeKit.Lit("DressLeafPink", new Color(0.62f, 0.26f, 0.46f), 0.05f, 0.35f, new Color(0.70f, 0.22f, 0.48f)); // Розовая крона.
            _dGlowCyan = RuntimeKit.Lit("DressGlowCyan", new Color(0.45f, 0.92f, 1f), 0f, 0.4f, new Color(0.45f, 1.45f, 1.85f)); // Яркие бирюзовые «фонарики» (для Bloom).
            _dGlowViolet = RuntimeKit.Lit("DressGlowViolet", new Color(0.72f, 0.50f, 1f), 0f, 0.4f, new Color(0.90f, 0.48f, 1.75f)); // Яркие фиолетовые «фонарики».
            _dBushTeal = RuntimeKit.Lit("DressBushTeal", new Color(0.14f, 0.42f, 0.40f), 0.05f, 0.32f, new Color(0.04f, 0.32f, 0.30f)); // Бирюзовые кусты (слабое свечение).
            _dBushViolet = RuntimeKit.Lit("DressBushViolet", new Color(0.32f, 0.20f, 0.46f), 0.05f, 0.32f, new Color(0.24f, 0.10f, 0.45f)); // Фиолетовые кусты.
            _dRust = RuntimeKit.Lit("DressRust", new Color(0.42f, 0.24f, 0.14f), 0.35f, 0.24f); // Ржавые опоры.
            _dRustDark = RuntimeKit.Lit("DressRustDark", new Color(0.24f, 0.15f, 0.11f), 0.30f, 0.22f); // Тёмная ржавчина/трубы.
            _dMetal = RuntimeKit.Lit("DressMetal", new Color(0.32f, 0.34f, 0.38f), 0.55f, 0.36f); // Металл.
            _dConcrete = RuntimeKit.Lit("DressConcrete", new Color(0.40f, 0.38f, 0.36f), 0.05f, 0.22f); // Бетонные основания.
            _dHazard = RuntimeKit.Lit("DressHazard", new Color(0.78f, 0.55f, 0.18f), 0.20f, 0.30f); // Облезлая жёлтая краска.
            _dLampAmber = RuntimeKit.Lit("DressLampAmber", new Color(1f, 0.62f, 0.25f), 0f, 0.30f, new Color(2.0f, 0.95f, 0.25f)); // Тёплая янтарная лампа (Bloom).
            _dCrystals = new[]
            {
                RuntimeKit.Lit("CrystalCyan", new Color(0.22f, 0.85f, 1f), 0.1f, 0.55f, new Color(0.25f, 1.0f, 1.3f)),
                RuntimeKit.Lit("CrystalViolet", new Color(0.62f, 0.32f, 1f), 0.1f, 0.5f, new Color(0.55f, 0.25f, 1.2f)),
                RuntimeKit.Lit("CrystalMagenta", new Color(1f, 0.34f, 0.72f), 0.1f, 0.5f, new Color(1.1f, 0.25f, 0.7f)),
                RuntimeKit.Lit("CrystalAmber", new Color(1f, 0.68f, 0.22f), 0.1f, 0.5f, new Color(1.1f, 0.65f, 0.2f))
            };
            // v0.64: PBR-карты и Normal Map для общих материалов карты (скалы/кора/органика/кристаллы/металл/резина) — как у новых моделей окружения.
            Material[] pm = { _dRockDark, _dRockMid, _dRockWarm, _dRockPale, _dTrunk, _dLeafCyan, _dLeafViolet, _dLeafPink, _dBushTeal, _dBushViolet, _dRust, _dRustDark, _dMetal, _dConcrete, _dHazard };
            string[] pn = { "DressRockDark", "DressRockMid", "DressRockWarm", "DressRockPale", "DressTrunk", "DressLeafCyan", "DressLeafViolet", "DressLeafPink", "DressBushTeal", "DressBushViolet", "DressRust", "DressRustDark", "DressMetal", "DressConcrete", "DressHazard" };
            for (int i = 0; i < pm.Length; i++) if (pm[i] != null) PbrTextures.Apply(pm[i], pn[i]);
            for (int i = 0; i < _dCrystals.Length; i++) if (_dCrystals[i] != null) PbrTextures.Apply(_dCrystals[i], "Crystal" + (i == 0 ? "Cyan" : (i == 1 ? "Violet" : (i == 2 ? "Magenta" : "Amber"))));
        }

        // Точка подходит для декора: внутри карты (вне гор периметра), не на проезде, не на площадке лут-зоны, не на отвесной скале, не слипается.
        bool DressSpotOk(float x, float z, float minRoute, float maxSlope, float minSpacing, bool nearPoiAllowed = false)
        {
            const float edge = 230f; // Горные хребты периметра не застраиваем.
            if (x < PlanetTerrain.TerrainXMin + edge || x > PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - edge || z < PlanetTerrain.TerrainZMin + edge || z > PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - edge) return false; // Внутри карты.
            if (Planet.IsNearRoute(x, z, minRoute)) return false; // Проезд и обочины свободны.
            if (NearOverlookXZ(x, z, 1.4f)) return false; // v1.09: не заваливаем декором настил и перила смотровых площадок.
            if (InGroveClearing(x, z, -0.4f)) return false; // v1.09: поляна у корней рощи свободна для кластера ресурсов.
            if (!nearPoiAllowed) // Обычный декор не ставим на выровненные площадки лут-зон.
            {
                IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; // Лут-зоны.
                for (int i = 0; i < pois.Count; i++) { float dx = x - pois[i].XZ.x, dz = z - pois[i].XZ.y, rr = pois[i].Radius + 7f; if (dx * dx + dz * dz < rr * rr) return false; } // Занято площадкой.
            }
            if (maxSlope < 50f) { const float e = 2.2f; float sx = (Planet.SurfaceHeight(x + e, z) - Planet.SurfaceHeight(x - e, z)) / (2f * e), sz = (Planet.SurfaceHeight(x, z + e) - Planet.SurfaceHeight(x, z - e)) / (2f * e); if (Mathf.Sqrt(sx * sx + sz * sz) > maxSlope) return false; } // Слишком крутой склон.
            if (minSpacing > 0f) { float sp2 = minSpacing * minSpacing; for (int i = 0; i < _dressPlaced.Count; i++) { Vector3 p = _dressPlaced[i]; float dx = x - p.x, dz = z - p.z; if (dx * dx + dz * dz < sp2) return false; } } // Слишком близко к другому объекту.
            return true; // Свободно.
        }

        void DressMark(float x, float z) { _dressPlaced.Add(new Vector3(x, 0f, z)); } // Занять точку.
        Vector3 DressGround(float x, float z) => new Vector3(x, Planet.SurfaceHeight(x, z), z); // Точка на поверхности Terrain.

        // Создаёт корневой фрейм объекта шага 3 на поверхности (мировая позиция + случайный/заданный поворот вокруг Y).
        Transform DressFrame(string name, Vector3 ground, float yaw)
        {
            Transform frame = RuntimeKit.Child(name, _worldRoot, Vector3.zero, Quaternion.Euler(0f, yaw, 0f)); // Пустой дочерний объект.
            frame.position = ground; // Мировая точка на поверхности.
            return frame; // Готово.
        }

        // ——— Генерация и расстановка по всей карте ———
        void BuildWorldDressing()
        {
            if (Planet == null || _worldRoot == null) return; // Мир не готов.
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); // Замер времени наполнения карты.
            DressInitMaterials(); // Общие материалы.
            _dressState = (uint)(CurrentSeed * 7919 + 4099); if (_dressState == 0) _dressState = 1; // Детерминированный сид.
            _dressPlaced.Clear(); DressObjectCount = DressRockCount = DressTreeCount = DressCrystalCount = DressBushCount = DressIndustrialCount = DressDebrisCount = DressLightCount = 0; // Сброс статистики.
            TreeSolidCount = 0; // v1.09: сброс счётчика твёрдых стволов.
            float L = Planet.RouteActualLength; // Длина маршрута (~8000 м).
            DressGroves(); // v1.09: 1) большие рощи (долина/подножие/склоны Горы) — первыми, чтобы занять поляны и кольца.
            DressCorridor(L); // 2) Обочины маршрута (по сторонам от трассы, проезд свободен).
            DressForestBelts(L); // v1.09: 3) дополнительные пояса деревьев — густая долина/подножие и склоны Горы (полотно свободно).
            DressCraters(); // 2) Вокруг кратеров (по кромке и выбросам).
            DressCanyons(); // 3) Вдоль каньонов и разломов.
            DressFarField(); // 4) Дальняя часть карты (плато, низины, склоны).
            DressIndustrialRoute(L); // 5) Индустриальные детали вдоль маршрута: опоры, трубы, янтарные маячки.
            DressSideDebris(); // 6) Обломки в боковых точках лута.
            Debug.Log($"[LunarVan] Map dressing (v1.09): objects={DressObjectCount} (rocks={DressRockCount}, trees={DressTreeCount}, groves={GroveCount} [{GroveTreeCount} trees], valleyBelt={ForestValleyTreeCount}, mountainBelt={ForestMountainTreeCount}, crystals={DressCrystalCount}, bushes={DressBushCount}, industrial={DressIndustrialCount}, debris={DressDebrisCount}), amberLights={DressLightCount}, time={sw.ElapsedMilliseconds} ms"); // Лог.
        }

        // 1) Обочины маршрута: плотная полоса декора в 27–115 м от оси (проезд ±23 м свободен).
        void DressCorridor(float L)
        {
            int placed = 0, tries = 0; // Скалы и валуны вдоль трассы.
            while (DressRockCount < 95 && tries++ < 2500) { float s = Mathf.Lerp(35f, L - 35f, DRand()), lat = (DRand() < 0.5f ? -1f : 1f) * Mathf.Lerp(29f, 112f, Mathf.Pow(DRand(), 1.35f)); Vector3 p = Planet.RoutePointAt(s, lat); if (!DressSpotOk(p.x, p.z, 26.5f, 1.05f, 5.5f)) continue; DressRock(DressGround(p.x, p.z), Mathf.Lerp(0.85f, 3.7f, Mathf.Pow(DRand(), 1.45f)), (int)(DRand() * 3f) % 3); DressMark(p.x, p.z); placed++; }
            tries = 0; int corridorTrees = 0; // v1.09: счётчик именно придорожных деревьев (DressTreeCount уже включает рощи/пояса).
            while (corridorTrees < 44 && tries++ < 6000) { float s = Mathf.Lerp(38f, L - 40f, DRand()), lat = (DRand() < 0.5f ? -1f : 1f) * Mathf.Lerp(27f, 112f, Mathf.Pow(DRand(), 1.25f)); Vector3 p = Planet.RoutePointAt(s, lat); if (!DressSpotOk(p.x, p.z, 26.0f, 0.90f, 6.0f)) continue; DressTree(DressGround(p.x, p.z), Mathf.Lerp(0.90f, 1.95f, DRand())); DressMark(p.x, p.z); placed++; corridorTrees++; }
            tries = 0; // Кристаллы.
            while (DressCrystalCount < 48 && tries++ < 2500) { float s = Mathf.Lerp(40f, L - 40f, DRand()), lat = (DRand() < 0.5f ? -1f : 1f) * Mathf.Lerp(29f, 108f, Mathf.Pow(DRand(), 1.25f)); Vector3 p = Planet.RoutePointAt(s, lat); if (!DressSpotOk(p.x, p.z, 26.5f, 1.10f, 6f)) continue; DressCrystal(DressGround(p.x, p.z), Mathf.Lerp(0.8f, 2.4f, Mathf.Pow(DRand(), 1.3f)), (int)(DRand() * 4f) % 4); DressMark(p.x, p.z); placed++; }
            tries = 0; // Кусты.
            while (DressBushCount < 115 && tries++ < 2500) { float s = Mathf.Lerp(32f, L - 32f, DRand()), lat = (DRand() < 0.5f ? -1f : 1f) * Mathf.Lerp(27f, 88f, Mathf.Pow(DRand(), 1.3f)); Vector3 p = Planet.RoutePointAt(s, lat); if (!DressSpotOk(p.x, p.z, 25.5f, 0.95f, 4.5f)) continue; DressBush(DressGround(p.x, p.z), Mathf.Lerp(0.55f, 1.4f, DRand())); DressMark(p.x, p.z); placed++; }
        }

        // 2) Вокруг кратеров: скалы и кристаллы на кромке/выбросах (радиус 1,03–1,32 R), кусты у подножия вала.
        void DressCraters()
        {
            List<PlanetTerrain.CraterSite> craters = Planet.CraterSites(); // Все кратеры.
            const int rockLimit = 200, crystalLimit = 74, bushLimit = 170; // Ограничители (95/48/115 из полосы вдоль трассы + 105/26/55 у кратеров).
            for (int c = 0; c < craters.Count; c++) // По кратерам.
            {
                float R = craters[c].Radius; if (R < 13f) continue; // Мелкие пропускаем.
                int slots = Mathf.Clamp(Mathf.RoundToInt(R / 15f), 1, 3); // 1–3 объекта на кратер.
                for (int k = 0; k < slots; k++) // По слотам.
                {
                    float a = DRand() * Mathf.PI * 2f, rad = R * Mathf.Lerp(1.04f, 1.32f, DRand()); // Азимут и радиус кольца.
                    float x = craters[c].Center.x + Mathf.Cos(a) * rad, z = craters[c].Center.z + Mathf.Sin(a) * rad; // Точка.
                    if (!DressSpotOk(x, z, 27f, 1.25f, 4.8f)) continue; // Занято/слишком круто/на трассе.
                    float r = DRand(); // Тип объекта.
                    if (r < 0.58f) { if (DressRockCount >= rockLimit) continue; DressRock(DressGround(x, z), Mathf.Lerp(1.1f, 3.8f, Mathf.Pow(DRand(), 1.3f)), (int)(DRand() * 3f) % 3); } // Скала/валун.
                    else if (r < 0.74f) { if (DressCrystalCount >= crystalLimit) continue; DressCrystal(DressGround(x, z), Mathf.Lerp(1.0f, 2.6f, DRand()), (int)(DRand() * 4f) % 4); } // Кристалл.
                    else { if (DressBushCount >= bushLimit) continue; DressBush(DressGround(x, z), Mathf.Lerp(0.65f, 1.4f, DRand())); } // Куст.
                    DressMark(x, z); // Занято.
                }
            }
        }

        // 3) Вдоль каньонов и разломов: скалы и кусты на бровках (HalfWidth + 2,5–9,5 м), проезд и дно не трогаем.
        void DressCanyons()
        {
            List<PlanetTerrain.CanyonSite> canyons = Planet.CanyonSites(); // Каньоны/разломы.
            const int rockLimit = 255, bushLimit = 192; // Ограничители (после кратеров +55 скал и +22 куста на бровки каньонов).
            for (int c = 0; c < canyons.Count; c++) // По каньонам.
            {
                Vector2[] pts = canyons[c].Pts; if (pts == null || pts.Length < 2) continue; float hw = canyons[c].HalfWidth; // Точки и полуширина.
                float acc = 0f, next = 18f + DRand() * 22f; // Шаг вдоль полилинии.
                for (int i = 0; i < pts.Length - 1; i++) // По сегментам.
                {
                    Vector2 a = pts[i], b = pts[i + 1]; float segLen = Vector2.Distance(a, b); if (segLen < 0.01f) continue; // Длина.
                    Vector2 dir = (b - a) / segLen, perp = new Vector2(dir.y, -dir.x); // Направление и нормаль.
                    while (next <= acc + segLen) // Точки на сегменте.
                    {
                        Vector2 p = Vector2.Lerp(a, b, (next - acc) / segLen); next += 36f + DRand() * 26f; // Следующая точка.
                        int side = DRand() < 0.5f ? -1 : 1; // Сторона бровки.
                        float off = hw + Mathf.Lerp(2.5f, 9.5f, DRand()); // Отступ от края.
                        float x = p.x + perp.x * side * off, z = p.y + perp.y * side * off; // Координаты.
                        if (!DressSpotOk(x, z, 27f, 1.3f, 5f)) continue; // Не на трассе/не слишком круто.
                        if (DRand() < 0.72f) { if (DressRockCount >= rockLimit) continue; DressRock(DressGround(x, z), Mathf.Lerp(1.0f, 3.5f, Mathf.Pow(DRand(), 1.3f)), (int)(DRand() * 3f) % 3); DressMark(x, z); } // Скала на бровке.
                        else { if (DressBushCount >= bushLimit) continue; DressBush(DressGround(x, z), Mathf.Lerp(0.6f, 1.25f, DRand())); DressMark(x, z); } // Куст.
                    }
                    acc += segLen; // Накопленная длина.
                }
            }
        }

        // 4) Дальняя часть карты: плато, низины и склоны вдали от трассы (до края горных хребтов периметра).
        void DressFarField()
        {
            int rocksTarget = DressRockCount + 48, crystalsTarget = DressCrystalCount + 20, treesTarget = DressTreeCount + 20, bushesTarget = DressBushCount + 22; // Цели по категориям (v1.09: в дальних полях 20 деревьев).
            int tries = 0; // Попытки.
            while ((DressRockCount < rocksTarget || DressCrystalCount < crystalsTarget || DressTreeCount < treesTarget || DressBushCount < bushesTarget) && tries++ < 9000) // Пока не набрали.
            {
                float x = Mathf.Lerp(PlanetTerrain.TerrainXMin + 245f, PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 245f, DRand()), z = Mathf.Lerp(PlanetTerrain.TerrainZMin + 245f, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 245f, DRand()); // Случайная точка карты.
                if (!DressSpotOk(x, z, 27f, 0.95f, 11f)) continue; // Редкая сетка вдали от трассы.
                float r = DRand(); Vector3 g = DressGround(x, z); // Тип объекта.
                if (DressRockCount < rocksTarget && (r < 0.5f || (DressCrystalCount >= crystalsTarget && DressTreeCount >= treesTarget && DressBushCount >= bushesTarget))) { DressRock(g, Mathf.Lerp(1.0f, 4.0f, Mathf.Pow(DRand(), 1.3f)), (int)(DRand() * 3f) % 3); DressMark(x, z); } // Скала.
                else if (DressCrystalCount < crystalsTarget && r < 0.68f) { DressCrystal(g, Mathf.Lerp(1.0f, 2.8f, DRand()), (int)(DRand() * 4f) % 4); DressMark(x, z); } // Кристалл.
                else if (DressTreeCount < treesTarget && r < 0.84f) { DressTree(g, Mathf.Lerp(1.0f, 2.1f, DRand())); DressMark(x, z); } // Дерево.
                else if (DressBushCount < bushesTarget) { DressBush(g, Mathf.Lerp(0.7f, 1.5f, DRand())); DressMark(x, z); } // Куст.
            }
        }

        // 5) Индустриальные детали вдоль маршрута: янтарные маячки каждые ~128 м, ржавые опоры и трубы по сторонам.
        void DressIndustrialRoute(float L)
        {
            int idx = 0; // Номер маячка.
            for (float s = 72f; s < L - 58f; s += 128f) // Янтарные маячки вдоль трассы.
            {
                idx++; float side = (idx % 2 == 0) ? 1f : -1f; float lat = side * Mathf.Lerp(25.8f, 28.8f, DRand()); // Сторона и удалённость (вне полосы проезда ±23 м).
                Vector3 p = Planet.RoutePointAt(s + (DRand() - 0.5f) * 14f, lat); // Точка на обочине.
                if (!DressSpotOk(p.x, p.z, 24.5f, 0.85f, 4.5f)) continue; // Свободно и не слишком круто.
                bool withLight = (idx % 3 == 0); // Каждый третий — с тёплым точечным светом (остальные светятся emission + Bloom).
                DressBeacon(DressGround(p.x, p.z), DRand() * 360f, withLight); DressMark(p.x, p.z); // Маячок.
            }
            idx = 0; // Ржавые опоры.
            for (float s = 130f; s < L - 95f; s += 176f)
            {
                idx++; float side = (idx % 2 == 0) ? -1f : 1f; float lat = side * Mathf.Lerp(32f, 48f, DRand()); // 32–48 м от оси.
                Vector3 p = Planet.RoutePointAt(s + (DRand() - 0.5f) * 20f, lat); // Точка.
                if (!DressSpotOk(p.x, p.z, 29f, 0.85f, 6.5f)) continue; // Свободно.
                DressSupport(DressGround(p.x, p.z), DRand() * 360f); DressMark(p.x, p.z); // Опора.
                if (idx % 2 == 0) { Vector3 q = Planet.RoutePointAt(s + 12f + DRand() * 18f, side * Mathf.Lerp(36f, 56f, DRand())); if (DressSpotOk(q.x, q.z, 31f, 0.8f, 6f)) { DressPipeRun(DressGround(q.x, q.z), DRand() * 360f); DressMark(q.x, q.z); } } // Иногда рядом труба.
            }
        }

        // 6) Обломки в боковых точках лута (вокруг сооружений на площадках POI, вне центра).
        void DressSideDebris()
        {
            IReadOnlyList<PlanetTerrain.SidePoi> pois = Planet.SidePois; // Лут-зоны.
            for (int i = 0; i < pois.Count; i++) // По зонам.
            {
                for (int k = 0; k < 3; k++) // По 3 обломка вокруг зоны.
                {
                    float a = DRand() * Mathf.PI * 2f, rad = Mathf.Lerp(10.5f, 16.5f, DRand()); // Азимут/радиус от центра зоны.
                    float x = pois[i].XZ.x + Mathf.Cos(a) * rad, z = pois[i].XZ.y + Mathf.Sin(a) * rad; // Координаты.
                    if (!DressSpotOk(x, z, 27f, 1.0f, 2.5f, true)) continue; // Свободно (площадка POI разрешена, но вне сооружения).
                    DressDebris(DressGround(x, z), DRand() * 360f); DressMark(x, z); // Обломок.
                }
            }
        }

        // ——— Фабрики 3D-объектов (примитивы с общими материалами, LODGroup, простые коллайдеры) ———

        // Острая инопланетная скала / группа валунов. variant: 0 — шпиль, 1 — валуны, 2 — кластер клинков.
        void DressRock(Vector3 ground, float size, int variant)
        {
            DressRockCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"DressRock_{DressRockCount}", ground, DRand() * 360f); // Фрейм.
            GameObject a, b, c, d = null; float h; // Части.
            if (variant == 0) // Острый скальный шпиль.
            {
                h = size * Mathf.Lerp(2.2f, 3.8f, DRand()); float w = size * Mathf.Lerp(0.55f, 0.85f, DRand()); // Габариты.
                a = RuntimeKit.Primitive(PrimitiveType.Cube, "Body", frame, new Vector3(0f, h * 0.42f, 0f), new Vector3(w, h, w * 0.82f), _dRockDark, Layers.Prop, false, 0.30f, new Vector3(Mathf.Lerp(-8f, 8f, DRand()), Mathf.Lerp(-25f, 25f, DRand()), Mathf.Lerp(-8f, 8f, DRand()))); // Тело.
                b = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardA", frame, new Vector3(size * 0.42f, h * 0.30f, size * 0.18f), new Vector3(w * 0.62f, h * 0.72f, w * 0.55f), _dRockPale, Layers.Prop, false, 0.28f, new Vector3(Mathf.Lerp(-22f, -8f, DRand()), Mathf.Lerp(10f, 40f, DRand()), Mathf.Lerp(12f, 30f, DRand()))); // Светлая грань.
                c = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardB", frame, new Vector3(-size * 0.40f, h * 0.24f, -size * 0.12f), new Vector3(w * 0.55f, h * 0.58f, w * 0.50f), _dRockMid, Layers.Prop, false, 0.28f, new Vector3(Mathf.Lerp(6f, 20f, DRand()), Mathf.Lerp(-30f, -10f, DRand()), Mathf.Lerp(-32f, -14f, DRand()))); // Вторая грань.
                d = RuntimeKit.Primitive(PrimitiveType.Sphere, "Foot", frame, new Vector3(0f, size * 0.10f, 0f), new Vector3(size * 1.25f, size * 0.42f, size * 1.05f), _dRockDark, Layers.Prop, false, 0.20f, new Vector3(0f, DRand() * 180f, 0f)); // Основание.
            }
            else if (variant == 1) // Группа валунов.
            {
                h = size * Mathf.Lerp(0.95f, 1.35f, DRand()); // Высота группы.
                a = RuntimeKit.Primitive(PrimitiveType.Sphere, "BoulderA", frame, new Vector3(0f, size * 0.40f, 0f), new Vector3(size * 1.55f, size * 1.05f, size * 1.30f), _dRockDark, Layers.Prop, false, 0.25f, new Vector3(Mathf.Lerp(-18f, 18f, DRand()), DRand() * 360f, Mathf.Lerp(-14f, 14f, DRand()))); // Главный валун.
                b = RuntimeKit.Primitive(PrimitiveType.Sphere, "BoulderB", frame, new Vector3(size * 0.95f, size * 0.28f, size * 0.25f), new Vector3(size * 0.95f, size * 0.72f, size * 0.85f), _dRockMid, Layers.Prop, false, 0.22f, new Vector3(Mathf.Lerp(-24f, 24f, DRand()), DRand() * 360f, Mathf.Lerp(-20f, 20f, DRand()))); // Второй.
                c = RuntimeKit.Primitive(PrimitiveType.Cube, "BoulderC", frame, new Vector3(-size * 0.82f, size * 0.20f, -size * 0.32f), new Vector3(size * 0.82f, size * 0.56f, size * 0.70f), _dRockWarm, Layers.Prop, false, 0.22f, new Vector3(Mathf.Lerp(-22f, 22f, DRand()), DRand() * 360f, Mathf.Lerp(-24f, 24f, DRand()))); // Третий.
                d = RuntimeKit.Primitive(PrimitiveType.Sphere, "BoulderD", frame, new Vector3(-size * 0.15f, size * 0.16f, size * 0.95f), new Vector3(size * 0.62f, size * 0.46f, size * 0.60f), _dRockPale, Layers.Prop, false, 0.20f, new Vector3(0f, DRand() * 360f, 0f)); // Мелкий.
            }
            else // Кластер острых скальных клинков.
            {
                h = size * Mathf.Lerp(2.0f, 3.1f, DRand()); // Высота.
                a = RuntimeKit.Primitive(PrimitiveType.Cube, "Body", frame, new Vector3(0f, h * 0.45f, 0f), new Vector3(size * 0.68f, h, size * 0.52f), _dRockDark, Layers.Prop, false, 0.30f, new Vector3(Mathf.Lerp(-12f, 12f, DRand()), Mathf.Lerp(-20f, 20f, DRand()), Mathf.Lerp(-12f, 12f, DRand()))); // Центральный клинок.
                b = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardA", frame, new Vector3(size * 0.55f, h * 0.30f, size * 0.10f), new Vector3(size * 0.46f, h * 0.66f, size * 0.40f), _dRockMid, Layers.Prop, false, 0.28f, new Vector3(Mathf.Lerp(-16f, 8f, DRand()), DRand() * 360f, Mathf.Lerp(14f, 34f, DRand()))); // Боковой клинок.
                c = RuntimeKit.Primitive(PrimitiveType.Cube, "ShardB", frame, new Vector3(-size * 0.52f, h * 0.26f, -size * 0.16f), new Vector3(size * 0.42f, h * 0.55f, size * 0.38f), _dRockPale, Layers.Prop, false, 0.28f, new Vector3(Mathf.Lerp(-10f, 18f, DRand()), DRand() * 360f, Mathf.Lerp(-34f, -14f, DRand()))); // Второй боковой.
                d = RuntimeKit.Primitive(PrimitiveType.Sphere, "Foot", frame, new Vector3(0f, size * 0.12f, 0f), new Vector3(size * 1.35f, size * 0.46f, size * 1.1f), _dRockDark, Layers.Prop, false, 0.20f, new Vector3(0f, DRand() * 180f, 0f)); // Основание.
            }
            float rr = Mathf.Max(0.52f, size * 0.68f), rh = Mathf.Max(rr * 2f, h * 0.78f); // v1.09: твёрдая капсула на каждый валун/скалу (радиус и высота по габаритам).
            AddSolidCapsule(frame, new Vector3(0f, h * 0.40f, 0f), rr, rh); // Капсульный коллайдер (слой Prop): ни игрок, ни броневик не проходят сквозь валун.
            AddDecorTag(frame.gameObject, 1, Mathf.Lerp(0.82f, 1.30f, Mathf.Clamp01(size / 4f)), 1f, new[] { "Foot" }); // v1.53: ВСЕ скалы/валуны — крупные (LargeLandmarks, без дистанционного/окклюзионного скрытия); на упрощённом LOD скрывается основание.
            AddLodGroup(frame, h * 1.15f, a.GetComponent<Renderer>(), b.GetComponent<Renderer>()); // LODGroup: полный силуэт → 2 основные части.
        }

        // Биолюминесцентное инопланетное дерево: ствол + ветвь + светящаяся крона + «фонарики» (Emission для Bloom).
        void DressTree(Vector3 ground, float size)
        {
            DressTreeCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"Flora_Tree_{DressTreeCount}", ground, DRand() * 360f); // Фрейм.
            float h = size * Mathf.Lerp(3.0f, 4.6f, DRand()), r = size * Mathf.Lerp(0.17f, 0.26f, DRand()); // Высота и радиус ствола.
            float style = DRand(); Material leaf = style < 0.42f ? _dLeafCyan : (style < 0.74f ? _dLeafViolet : _dLeafPink); Material glow = style < 0.5f ? _dGlowCyan : _dGlowViolet; // Палитра.
            GameObject trunk = RuntimeKit.Primitive(PrimitiveType.Cylinder, "Trunk", frame, new Vector3(0f, h * 0.45f, 0f), new Vector3(r * 2f, h * 0.45f, r * 2f), _dTrunk, Layers.Prop, false, 0.28f, new Vector3(Mathf.Lerp(-5f, 5f, DRand()), 0f, Mathf.Lerp(-5f, 5f, DRand()))); // Ствол.
            GameObject branch = RuntimeKit.Primitive(PrimitiveType.Cube, "Branch", frame, new Vector3(r * 2.0f, h * 0.66f, 0f), new Vector3(r * 0.85f, h * 0.44f, r * 0.85f), _dTrunk, Layers.Prop, false, 0.26f, new Vector3(0f, DRand() * 360f, Mathf.Lerp(-42f, -28f, DRand()))); // Ветвь.
            GameObject canopyA = RuntimeKit.Primitive(PrimitiveType.Sphere, "CanopyA", frame, new Vector3(0f, h * 0.96f, 0f), new Vector3(size * 2.15f, size * 1.25f, size * 2.15f), leaf, Layers.Prop, false, 0.36f, new Vector3(Mathf.Lerp(-12f, 12f, DRand()), DRand() * 360f, Mathf.Lerp(-10f, 10f, DRand()))); // Основная крона.
            GameObject canopyB = RuntimeKit.Primitive(PrimitiveType.Sphere, "CanopyB", frame, new Vector3(size * 0.85f, h * 0.82f, size * 0.30f), new Vector3(size * 1.30f, size * 0.88f, size * 1.30f), leaf, Layers.Prop, false, 0.34f, new Vector3(Mathf.Lerp(-18f, 18f, DRand()), DRand() * 360f, Mathf.Lerp(-16f, 16f, DRand()))); // Боковая крона.
            GameObject bulbA = RuntimeKit.Primitive(PrimitiveType.Sphere, "GlowBulb", frame, new Vector3(-size * 0.55f, h * 0.88f, -size * 0.30f), Vector3.one * (size * 0.38f), glow, Layers.Prop, false, 0.40f); // Светящийся плод.
            GameObject bulbB = RuntimeKit.Primitive(PrimitiveType.Sphere, "GlowBulbB", frame, new Vector3(size * 0.62f, h * 1.02f, size * 0.25f), Vector3.one * (size * 0.28f), glow, Layers.Prop, false, 0.40f); // Второй плод.
            frame.gameObject.layer = Layers.Prop; // v1.09: корень дерева на слое Prop (игрок/броневик видят капсулу ствола).
            AddSolidCapsule(frame, new Vector3(0f, h * 0.38f, 0f), Mathf.Max(0.42f, r * 2.4f), Mathf.Max(1.8f, h * 0.82f)); // v1.09: твёрдая капсула ствола (высота ≥ 1,8 м, радиус ≥ 0,42 м).
            TreeSolidCount++; // Учтено дерево с твёрдым коллайдером.
            AddDecorTag(frame.gameObject, 1, 0.95f, Mathf.Lerp(0.55f, 1f, DRand()), new[] { "GlowBulbB", "Branch" }); // Крупный декор; на упрощённом LOD скрываются ветвь и мелкий плод.
            AddLodGroup(frame, h * 1.2f, trunk.GetComponent<Renderer>(), canopyA.GetComponent<Renderer>(), canopyB.GetComponent<Renderer>()); // LODGroup.
        }

        // Биолюминесцентный кристалл: каменный холм + центральный шард + боковые светящиеся шарды.
        void DressCrystal(Vector3 ground, float size, int colorIdx)
        {
            DressCrystalCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"DressCrystal_{DressCrystalCount}", ground, DRand() * 360f); // Фрейм.
            SinkCrystalFrame(frame); // v1.57: декоративные друзы тоже сажаются в грунт по Raycast с заглублением -0.38 м.
            Material cm = _dCrystals[Mathf.Clamp(colorIdx, 0, _dCrystals.Length - 1)]; // Цвет кристалла.
            GameObject mound = RuntimeKit.Primitive(PrimitiveType.Sphere, "Mound", frame, new Vector3(0f, size * 0.10f, 0f), new Vector3(size * 1.65f, size * 0.45f, size * 1.40f), _dRockDark, Layers.Prop, false, 0.22f, new Vector3(0f, DRand() * 180f, 0f)); // Каменное основание.
            GameObject core = RuntimeKit.Primitive(PrimitiveType.Cube, "Core", frame, new Vector3(0f, size * 1.02f, 0f), new Vector3(size * 0.46f, size * 2.04f, size * 0.46f), cm, Layers.Prop, false, 0.55f, new Vector3(Mathf.Lerp(-14f, 14f, DRand()), Mathf.Lerp(-30f, 30f, DRand()), Mathf.Lerp(-14f, 14f, DRand()))); // Центральный шард.
            int shards = 2 + (int)(DRand() * 2.9f); GameObject shardA = null, shardB = null; // Боковые шарды.
            for (int k = 0; k < shards; k++) // По шардам.
            {
                float ang = k * Mathf.PI * 2f / shards + DRand() * 0.7f, rad = size * Mathf.Lerp(0.25f, 0.78f, DRand()), sh = size * Mathf.Lerp(0.55f, 1.35f, DRand()), sw = size * Mathf.Lerp(0.15f, 0.30f, DRand()); // Позиция/размер.
                GameObject shard = RuntimeKit.Primitive(PrimitiveType.Cube, "Shard" + k, frame, new Vector3(Mathf.Cos(ang) * rad, sh * 0.58f, Mathf.Sin(ang) * rad), new Vector3(sw, sh * 1.45f, sw), cm, Layers.Prop, false, 0.55f, new Vector3(Mathf.Lerp(-26f, 26f, DRand()), DRand() * 360f, Mathf.Lerp(-26f, 26f, DRand()))); // Шард.
                if (shardA == null) shardA = shard; else if (shardB == null) shardB = shard; // Запоминаем два основных.
            }
            if (size >= 1.2f) AddSolidSphere(frame, new Vector3(0f, size * 0.72f, 0f), size * 0.82f); // Простой коллайдер.
            if (size >= 2.15f && DRand() < 0.40f) { AddDecorLight(frame, "CrystalLightMinor", new Vector3(0f, size * 1.25f, 0f), colorIdx == 0 ? new Color(0.35f, 0.9f, 1f) : (colorIdx == 1 ? new Color(0.65f, 0.45f, 1f) : (colorIdx == 2 ? new Color(1f, 0.45f, 0.8f) : new Color(1f, 0.75f, 0.35f))), 1.1f, 8f); } // Редкая подсветка крупных кристаллов (High/Ultra).
            AddDecorTag(frame.gameObject, size >= 2.0f ? 1 : 0, 0.92f, 1f, new[] { "Mound" }); // Декор; на упрощённом LOD скрывается основание.
            AddLodGroup(frame, size * 2.2f, core.GetComponent<Renderer>(), shardA != null ? shardA.GetComponent<Renderer>() : core.GetComponent<Renderer>(), shardB != null ? shardB.GetComponent<Renderer>() : core.GetComponent<Renderer>()); // LODGroup.
        }

        // Биолюминесцентный куст: 2–3 лиственных кома со слабым свечением и 2 ярких «фонарика».
        void DressBush(Vector3 ground, float size)
        {
            DressBushCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"Flora_Bush_{DressBushCount}", ground, DRand() * 360f); // Фрейм (имя Flora_ — учитывается в статистике флоры).
            bool teal = DRand() < 0.55f; Material leaf = teal ? _dBushTeal : _dBushViolet; Material glow = teal ? _dGlowCyan : _dGlowViolet; // Палитра.
            GameObject a = RuntimeKit.Primitive(PrimitiveType.Sphere, "BushA", frame, new Vector3(0f, size * 0.44f, 0f), new Vector3(size * 1.45f, size * 0.82f, size * 1.25f), leaf, Layers.Prop, false, 0.30f, new Vector3(Mathf.Lerp(-10f, 10f, DRand()), DRand() * 360f, Mathf.Lerp(-10f, 10f, DRand()))); // Основной ком.
            GameObject b = RuntimeKit.Primitive(PrimitiveType.Sphere, "BushB", frame, new Vector3(size * 0.72f, size * 0.32f, size * 0.25f), new Vector3(size * 0.95f, size * 0.62f, size * 0.85f), leaf, Layers.Prop, false, 0.30f, new Vector3(0f, DRand() * 360f, 0f)); // Боковой ком.
            GameObject c = RuntimeKit.Primitive(PrimitiveType.Sphere, "BudA", frame, new Vector3(-size * 0.32f, size * 0.82f, size * 0.22f), Vector3.one * (size * 0.24f), glow, Layers.Prop, false, 0.40f); // Светящийся бутон.
            GameObject d = RuntimeKit.Primitive(PrimitiveType.Sphere, "BudB", frame, new Vector3(size * 0.48f, size * 0.66f, -size * 0.30f), Vector3.one * (size * 0.18f), glow, Layers.Prop, false, 0.40f); // Второй бутон.
            AddDecorTag(frame.gameObject, 0, 0.80f, Mathf.Lerp(0.45f, 1f, DRand()), new[] { "BudB" }); // Мелкий декор; плотность зависит от пресета.
            AddLodGroup(frame, size * 1.25f, a.GetComponent<Renderer>(), c.GetComponent<Renderer>()); // LODGroup.
        }

        // Ржавая индустриальная опора: две стойки, ригель, раскос, бетонные базы, обломок трубы и янтарная лампа.
        void DressSupport(Vector3 ground, float yaw)
        {
            DressIndustrialCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"DressSupport_{DressIndustrialCount}", ground, yaw); // Фрейм.
            float h = Mathf.Lerp(4.4f, 5.6f, DRand()); // Высота опоры.
            GameObject p1 = RuntimeKit.Primitive(PrimitiveType.Cube, "PostL", frame, new Vector3(-1.15f, h * 0.5f, 0f), new Vector3(0.28f, h, 0.28f), _dRust, Layers.Prop, false, 0.30f, new Vector3(0f, 0f, Mathf.Lerp(-4f, 4f, DRand()))); // Левая стойка.
            GameObject p2 = RuntimeKit.Primitive(PrimitiveType.Cube, "PostR", frame, new Vector3(1.15f, h * 0.5f, 0f), new Vector3(0.28f, h, 0.28f), _dRustDark, Layers.Prop, false, 0.30f, new Vector3(0f, 0f, Mathf.Lerp(-4f, 4f, DRand()))); // Правая стойка.
            GameObject beam = RuntimeKit.Primitive(PrimitiveType.Cube, "Beam", frame, new Vector3(0f, h * 0.86f, 0f), new Vector3(3.0f, 0.24f, 0.30f), _dMetal, Layers.Prop, false, 0.38f); // Ригель.
            GameObject brace = RuntimeKit.Primitive(PrimitiveType.Cube, "Brace", frame, new Vector3(0f, h * 0.54f, 0f), new Vector3(2.7f, 0.12f, 0.16f), _dRust, Layers.Prop, false, 0.26f, new Vector3(0f, 0f, Mathf.Lerp(24f, 34f, DRand()))); // Раскос.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BaseL", frame, new Vector3(-1.15f, 0.22f, 0f), new Vector3(0.72f, 0.46f, 0.72f), _dConcrete, Layers.Prop, false, 0.2f); // Бетонная база.
            RuntimeKit.Primitive(PrimitiveType.Cube, "BaseR", frame, new Vector3(1.15f, 0.22f, 0f), new Vector3(0.72f, 0.46f, 0.72f), _dConcrete, Layers.Prop, false, 0.2f); // Вторая база.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "Pipe", frame, new Vector3(0.25f, h * 1.02f, 0.24f), new Vector3(0.26f, 1.7f, 0.26f), _dRustDark, Layers.Prop, false, 0.3f, new Vector3(0f, 0f, 90f)); // Обломок трубы на ригеле.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hazard", frame, new Vector3(0f, h * 0.86f, -0.17f), new Vector3(2.4f, 0.10f, 0.03f), _dHazard, Layers.Prop, false, 0.3f); // Облезлая жёлтая полоса.
            GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0.95f, h * 0.78f, -0.26f), Vector3.one * 0.24f, _dLampAmber, Layers.Prop, false, 0.35f); // Янтарный фонарь (Emission).
            AddSolidBox(frame, new Vector3(0f, h * 0.46f, 0f), new Vector3(2.9f, h * 0.92f, 0.55f)); // Простой коробчатый коллайдер опоры.
            AddDecorTag(frame.gameObject, 1, 1.0f, 1f, new[] { "Brace", "Hazard", "Pipe" }); // Крупный декор; детали скрываются на упрощённом LOD.
            AddLodGroup(frame, h, p1.GetComponent<Renderer>(), p2.GetComponent<Renderer>(), beam.GetComponent<Renderer>()); // LODGroup.
        }

        // Упавший ржавый трубопровод на бетонных подушках (5–9 м) с обломком и лампой-маркером.
        void DressPipeRun(Vector3 ground, float yaw)
        {
            DressIndustrialCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"DressPipe_{DressIndustrialCount}", ground, yaw); // Фрейм.
            float len = Mathf.Lerp(5.5f, 9.5f, DRand()), tilt = Mathf.Lerp(-5f, 5f, DRand()); // Длина и наклон.
            GameObject a = RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeA", frame, new Vector3(0f, 0.42f, 0f), new Vector3(0.44f, len * 0.5f, 0.44f), _dRust, Layers.Prop, false, 0.3f, new Vector3(90f, 0f, tilt)); // Основная труба.
            GameObject b = RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeB", frame, new Vector3(0.55f, 0.30f, 0.45f), new Vector3(0.30f, len * 0.32f, 0.30f), _dRustDark, Layers.Prop, false, 0.3f, new Vector3(90f, 18f, tilt + 6f)); // Боковая труба.
            GameObject s1 = RuntimeKit.Primitive(PrimitiveType.Cube, "SaddleA", frame, new Vector3(0f, 0.20f, -len * 0.28f), new Vector3(0.85f, 0.40f, 0.55f), _dConcrete, Layers.Prop, false, 0.2f); // Подушка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "SaddleB", frame, new Vector3(0f, 0.20f, len * 0.28f), new Vector3(0.85f, 0.40f, 0.55f), _dConcrete, Layers.Prop, false, 0.2f); // Вторая подушка.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Flange", frame, new Vector3(0f, 0.42f, len * 0.46f), new Vector3(0.62f, 0.62f, 0.10f), _dMetal, Layers.Prop, false, 0.4f); // Фланец.
            RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0.55f, 0.62f, -len * 0.30f), Vector3.one * 0.20f, _dLampAmber, Layers.Prop, false, 0.35f); // Янтарный маркер.
            AddSolidBox(frame, new Vector3(0.2f, 0.38f, 0f), new Vector3(1.3f, 0.7f, len * 0.96f)); // Простой коробчатый коллайдер.
            AddDecorTag(frame.gameObject, 1, 0.95f, 1f, new[] { "Flange", "PipeB" }); // Декор; на упрощённом LOD скрываются детали.
            AddLodGroup(frame, 0.9f, a.GetComponent<Renderer>(), s1.GetComponent<Renderer>()); // LODGroup.
        }

        // Индустриальный маячок с тёплым янтарным светом: ржавый столб, бетонная база, козырёк и светящаяся лампа (+ Point Light на каждом третьем).
        void DressBeacon(Vector3 ground, float yaw, bool withLight)
        {
            DressIndustrialCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"RoadBeacon_{DressIndustrialCount}", ground, yaw); // Фрейм.
            float h = Mathf.Lerp(3.3f, 4.4f, DRand()); // Высота маячка.
            GameObject post = RuntimeKit.Primitive(PrimitiveType.Cylinder, "Post", frame, new Vector3(0f, h * 0.5f, 0f), new Vector3(0.26f, h * 0.5f, 0.26f), _dRustDark, Layers.Prop, false, 0.3f, new Vector3(Mathf.Lerp(-4f, 4f, DRand()), 0f, Mathf.Lerp(-4f, 4f, DRand()))); // Столб.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Base", frame, new Vector3(0f, 0.16f, 0f), new Vector3(0.62f, 0.32f, 0.62f), _dConcrete, Layers.Prop, false, 0.2f); // Бетонная база.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Head", frame, new Vector3(0f, h + 0.02f, 0f), new Vector3(0.40f, 0.34f, 0.34f), _dMetal, Layers.Prop, false, 0.4f); // Корпус фонаря.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Cap", frame, new Vector3(0f, h + 0.22f, 0f), new Vector3(0.50f, 0.06f, 0.44f), _dRust, Layers.Prop, false, 0.3f); // Козырёк.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hazard", frame, new Vector3(0f, 1.15f, 0f), new Vector3(0.31f, 0.16f, 0.31f), _dHazard, Layers.Prop, false, 0.3f); // Облезлая жёлтая полоса на столбе.
            GameObject lamp = RuntimeKit.Primitive(PrimitiveType.Sphere, "Lamp", frame, new Vector3(0f, h, -0.20f), new Vector3(0.25f, 0.25f, 0.16f), _dLampAmber, Layers.Prop, false, 0.4f); // Янтарная лампа (Emission + Bloom).
            if (withLight) { AddDecorLight(frame, "WarmBeaconLight", new Vector3(0f, h + 0.05f, -0.28f), new Color(1f, 0.62f, 0.28f), 1.15f, 9f); DressLightCount++; } // Тёплый точечный свет (второстепенный — включается на High/Ultra).
            AddSolidBox(frame, new Vector3(0f, 1.1f, 0f), new Vector3(0.42f, 2.2f, 0.42f)); // Простой коллайдер столба.
            AddDecorTag(frame.gameObject, 1, 1.12f, 1f, new[] { "Cap" }); // Декор.
            AddLodGroup(frame, h + 0.4f, post.GetComponent<Renderer>(), lamp.GetComponent<Renderer>()); // LODGroup.
        }

        // Обломки у боковых лут-зон: погнутая плита, ржавый бак/цилиндр, обломок трубы и бетонный блок.
        void DressDebris(Vector3 ground, float yaw)
        {
            DressDebrisCount++; DressObjectCount++; // Счётчики.
            Transform frame = DressFrame($"SideDebris_{DressDebrisCount}", ground, yaw); // Фрейм.
            GameObject a = RuntimeKit.Primitive(PrimitiveType.Cube, "Plate", frame, new Vector3(0f, 0.34f, 0f), new Vector3(1.9f, 0.10f, 1.2f), _dRust, Layers.Prop, false, 0.3f, new Vector3(Mathf.Lerp(18f, 34f, DRand()), Mathf.Lerp(-20f, 20f, DRand()), Mathf.Lerp(-16f, 16f, DRand()))); // Погнутая плита.
            GameObject b = RuntimeKit.Primitive(PrimitiveType.Cylinder, "Tank", frame, new Vector3(0.85f, 0.45f, 0.25f), new Vector3(0.62f, 0.45f, 0.62f), _dRustDark, Layers.Prop, false, 0.3f, new Vector3(Mathf.Lerp(-8f, 8f, DRand()), DRand() * 360f, Mathf.Lerp(-8f, 8f, DRand()))); // Бак.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Crate", frame, new Vector3(-0.95f, 0.30f, -0.35f), new Vector3(0.85f, 0.60f, 0.75f), _dConcrete, Layers.Prop, false, 0.2f, new Vector3(0f, Mathf.Lerp(-25f, 25f, DRand()), 0f)); // Блок.
            RuntimeKit.Primitive(PrimitiveType.Cylinder, "PipeBit", frame, new Vector3(0.2f, 0.22f, -0.85f), new Vector3(0.24f, 0.95f, 0.24f), _dMetal, Layers.Prop, false, 0.35f, new Vector3(90f, Mathf.Lerp(-40f, 40f, DRand()), 0f)); // Обломок трубы.
            RuntimeKit.Primitive(PrimitiveType.Cube, "Hazard", frame, new Vector3(0.85f, 0.45f, 0.56f), new Vector3(0.34f, 0.20f, 0.03f), _dHazard, Layers.Prop, false, 0.3f); // Жёлтая наклейка бака.
            AddSolidBox(frame, new Vector3(0f, 0.42f, 0f), new Vector3(2.6f, 0.84f, 1.8f)); // Простой коробчатый коллайдер.
            AddDecorTag(frame.gameObject, 1, 0.90f, 1f, new[] { "PipeBit", "Hazard" }); // Декор.
            AddLodGroup(frame, 1.0f, a.GetComponent<Renderer>(), b.GetComponent<Renderer>()); // LODGroup.
        }
    }
}
