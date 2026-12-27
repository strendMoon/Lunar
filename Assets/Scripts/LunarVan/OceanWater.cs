using UnityEngine; // Unity API.
using UnityEngine.Rendering; // ShadowCastingMode.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.16: бескрайний токсичный океан вокруг острова. Строит гигантскую водную гладь (60×60 км, до самого горизонта/Far Clip),
    /// URP-шейдер LunarVan/ToxicOcean (тёмная инопланетная вода, Normal Map рябь, блики солнца и планеты, отражение неба,
    /// мягкая пена у берега по рантайм-маске высот Terrain). Коллайдер на слое Water (4) нужен только для SphereCast
    /// орбитальной камеры наблюдателя и не участвует в физике игрока/броневика.
    /// </summary>
    public class OceanWater : MonoBehaviour
    {
        public const string ShaderName = "LunarVan/ToxicOcean"; // Имя URP-шейдера воды.
        public const float OceanHalfExtent = 30000f; // Полуразмер водной глади (60×60 км — далеко за Far Clip 16000 м).
        public const float WaterLevel = PlanetTerrain.WaterLevel; // Уровень океана (−20 м).
        public const int MaskResolution = 512; // Разрешение карты пены/отмелей (≈12–20 м/тексель на карте 6×10 км).
        public const int NormalResolution = 256; // Разрешение процедурной Normal Map ряби.

        public Material OceanMaterial { get; private set; } // Материал воды (для тестов/настройки).
        public Texture2D NormalMap { get; private set; } // Процедурная бесшовная Normal Map ряби.
        public Texture2D ShoreMask { get; private set; } // Маска берега: R — пена/прибой, G — мелководье.
        public BoxCollider SurfaceCollider { get; private set; } // Коллайдер поверхности на слое Water (только для камер/запросов).
        public MeshRenderer SurfaceRenderer { get; private set; } // Рендерер водной глади.
        public float Level => WaterLevel; // Уровень воды.
        public Vector3 SurfaceCenter => transform.position; // Центр водной глади (X, WaterLevel, Z).
        public float MinSurfaceY => SurfaceCollider != null ? SurfaceCollider.bounds.min.y : WaterLevel; // Нижняя грань коллайдера воды.
        public float MaxSurfaceY => SurfaceCollider != null ? SurfaceCollider.bounds.max.y : WaterLevel; // Верхняя грань коллайдера воды (= уровень воды).

        Mesh _mesh; // Квадр воды.

        // Создаёт океан под переданным корнем мира (пересоздаётся вместе с экспедицией).
        public static OceanWater Create(Transform parent, PlanetTerrain planet)
        {
            GameObject go = new GameObject("Ocean"); // Объект океана.
            go.transform.SetParent(parent, false); // В сгенерированный мир.
            go.layer = Layers.Water; // Слой воды (4) — участник SphereCast наблюдателя, но не физики игры.
            float cx = PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX * 0.5f; // Центр карты по X.
            float cz = PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ * 0.5f; // Центр карты по Z.
            go.transform.position = new Vector3(cx, WaterLevel, cz); // Водная гладь на уровне −20 м.
            OceanWater ocean = go.AddComponent<OceanWater>(); // Компонент.
            ocean.Build(planet); // Геометрия, шейдер, текстуры, коллайдер.
            return ocean; // Готово.
        }

        void Build(PlanetTerrain planet)
        {
            // --- Гигантский квадр 60×60 км (2 треугольника, водная гладь до горизонта) ---
            float e = OceanHalfExtent; // Полуразмер.
            _mesh = new Mesh { name = "OceanSurface" }; // Меш.
            _mesh.SetVertices(new System.Collections.Generic.List<Vector3> { new Vector3(-e, 0f, -e), new Vector3(-e, 0f, e), new Vector3(e, 0f, e), new Vector3(e, 0f, -e) }); // Углы (XZ-плоскость).
            _mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0); // Нормаль вверх (+Y).
            _mesh.SetNormals(new System.Collections.Generic.List<Vector3> { Vector3.up, Vector3.up, Vector3.up, Vector3.up }); // Нормали вверх.
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(e * 2f, 4f, e * 2f)); // Огромные границы (не отсекается камерой).
            _mesh.UploadMeshData(false); // Загружаем.
            MeshFilter mf = gameObject.AddComponent<MeshFilter>(); mf.sharedMesh = _mesh; // Фильтр.
            SurfaceRenderer = gameObject.AddComponent<MeshRenderer>(); // Рендерер.
            SurfaceRenderer.shadowCastingMode = ShadowCastingMode.Off; SurfaceRenderer.receiveShadows = false; SurfaceRenderer.lightProbeUsage = LightProbeUsage.Off; SurfaceRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off; // Без теней/проб (кастомный шейдер).
            // --- Текстуры: бесшовная Normal Map ряби и маска берега (пена/отмель) по высотам Terrain ---
            NormalMap = BuildRippleNormalMap(NormalResolution); // Normal Map.
            ShoreMask = BuildShoreMask(planet, MaskResolution); // Маска берега.
            // --- URP-материал воды ---
            Shader sh = Shader.Find(ShaderName); // Наш шейдер из Resources/Shaders.
            if (sh == null) { Debug.LogWarning("[LunarVan] Шейдер " + ShaderName + " не найден — океан будет использовать URP/Lit fallback."); sh = Shader.Find("Universal Render Pipeline/Lit"); } // Запасной вариант.
            OceanMaterial = new Material(sh) { name = "ToxicOceanMat" }; // Материал (рантайм).
            OceanMaterial.SetColor("_DeepColor", new Color(0.010f, 0.060f, 0.080f, 1f)); // Тёмная глубокая инопланетная вода (тёмный бирюзово-синий).
            OceanMaterial.SetColor("_ShallowColor", new Color(0.045f, 0.30f, 0.30f, 1f)); // Бирюзовое мелководье.
            OceanMaterial.SetColor("_FoamColor", new Color(0.78f, 0.94f, 0.90f, 1f)); // Мягкая пена у берега.
            OceanMaterial.SetColor("_HorizonColor", new Color(0.22f, 0.27f, 0.42f, 1f)); // Отражение горизонта.
            OceanMaterial.SetColor("_ZenithColor", new Color(0.03f, 0.05f, 0.12f, 1f)); // Отражение зенита.
            OceanMaterial.SetColor("_PlanetColor", new Color(0.75f, 0.60f, 1.0f, 1f)); // Блики планеты (сиреневый гигант).
            OceanMaterial.SetVector("_PlanetDir", new Vector4(0.46f, 0.17f, 0.87f, 0f)); // Направление на гигантскую планету (как в небе).
            OceanMaterial.SetTexture("_NormalMap", NormalMap); // Normal Map ряби.
            OceanMaterial.SetTexture("_ShoreMask", ShoreMask); // Маска берега.
            OceanMaterial.SetVector("_MaskOrigin", new Vector4(PlanetTerrain.TerrainXMin, PlanetTerrain.TerrainZMin, 0f, 0f)); // Мировое начало маски.
            OceanMaterial.SetVector("_MaskSize", new Vector4(PlanetTerrain.TerrainSizeX, PlanetTerrain.TerrainSizeZ, 1f / PlanetTerrain.TerrainSizeX, 1f / PlanetTerrain.TerrainSizeZ)); // Размер и обратные величины.
            OceanMaterial.SetFloat("_NormalTiling", 0.017f); OceanMaterial.SetFloat("_NormalStrength", 0.42f); OceanMaterial.SetFloat("_WaveSpeed", 0.032f); OceanMaterial.SetFloat("_FoamSharpen", 1.25f); OceanMaterial.SetFloat("_SunSpecBoost", 1.0f); // Параметры ряби/бликов.
            SurfaceRenderer.sharedMaterial = OceanMaterial; // Назначаем.
            // --- Коллайдер водной поверхности на слое Water: верх ровно на WaterLevel; игровая физика слой Water игнорирует ---
            SurfaceCollider = gameObject.AddComponent<BoxCollider>(); // Коробка.
            SurfaceCollider.center = new Vector3(0f, -1f, 0f); SurfaceCollider.size = new Vector3(e * 2f, 2f, e * 2f); // Толщина 2 м, верх = y=0 локально (= WaterLevel).
            Physics.SyncTransforms(); // Синхронизируем границы для SphereCast.
            Debug.Log($"[LunarVan] Ocean v1.16: level={WaterLevel:0.0} m, surface={e * 2f:0}×{e * 2f:0} m, shader={(sh != null ? sh.name : "null")}, mask={MaskResolution}px, colliderTopY={SurfaceCollider.bounds.max.y:0.0}"); // Лог.
        }

        // Процедурная бесшовная Normal Map лёгкой ряби: сумма направленных волн с целыми пространственными частотами (тор),
        // из высот аналитически берутся наклоны; R/G — наклоны по X/Z, B — вверх (шейдер трактует RGB напрямую).
        public static Texture2D BuildRippleNormalMap(int res)
        {
            float[,] h = new float[res, res]; // Карта высот ряби.
            // (kx, ky, phase, amplitude) — целые частоты обеспечивают бесшовность при повторе текстуры.
            float[,] waves =
            {
                { 3f, 1f, 0.3f, 0.55f }, { -2f, 4f, 1.7f, 0.42f }, { 6f, -3f, 4.1f, 0.26f }, { -5f, -6f, 2.4f, 0.20f },
                { 9f, 4f, 5.2f, 0.13f }, { -11f, 7f, 0.9f, 0.10f }, { 14f, -9f, 3.3f, 0.07f }, { -17f, -13f, 1.1f, 0.055f }, { 21f, 16f, 4.6f, 0.040f }
            };
            for (int y = 0; y < res; y++) // По строкам (Z).
            {
                float v = y / (float)res; // 0..1.
                for (int x = 0; x < res; x++) // По столбцам (X).
                {
                    float u = x / (float)res; float sum = 0f; // Сумма волн.
                    for (int w = 0; w < waves.GetLength(0); w++) // По волнам.
                    {
                        float kx = waves[w, 0], ky = waves[w, 1], ph = waves[w, 2], amp = waves[w, 3]; // Параметры.
                        sum += amp * Mathf.Sin(2f * Mathf.PI * (kx * u + ky * v) + ph); // Бесшовная синусоида на торе.
                    }
                    h[y, x] = sum; // Высота.
                }
            }
            Texture2D tex = new Texture2D(res, res, TextureFormat.RGB24, true, true) { name = "OceanRippleNormal", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 }; // Линейная (не sRGB) текстура.
            Color[] px = new Color[res * res]; // Пиксели.
            const float slopeScale = 0.55f; // Крутизна нормалей (умеренная рябь).
            for (int y = 0; y < res; y++) // По строкам.
            {
                int ym = (y - 1 + res) % res, yp = (y + 1) % res; // Соседи с заворотом (бесшовно).
                for (int x = 0; x < res; x++) // По столбцам.
                {
                    int xm = (x - 1 + res) % res, xp = (x + 1) % res; // Соседи.
                    float dx = -(h[y, xp] - h[y, xm]) * slopeScale; // Наклон по X.
                    float dz = -(h[yp, x] - h[ym, x]) * slopeScale; // Наклон по Z.
                    Vector3 n = new Vector3(dx, dz, 1f).normalized; // Нормаль (Z — вверх в касательном пространстве).
                    px[y * res + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f); // Кодируем 0..1.
                }
            }
            tex.SetPixels(px); tex.Apply(true, false); // Применяем с мип-уровнями.
            return tex; // Готово.
        }

        // Маска берега по фактическим высотам Terrain: R — пена/прибой (глубина 0..32 м), G — мелководье (0..90 м),
        // плавно затухает к кромке Terrain, чтобы за пределами карты бескрайний океан оставался глубоким без шва.
        public static Texture2D BuildShoreMask(PlanetTerrain planet, int res)
        {
            Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, true, true) { name = "OceanShoreMask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 }; // Линейная текстура-маска.
            Color32[] px = new Color32[res * res]; // Пиксели.
            float xMin = PlanetTerrain.TerrainXMin, zMin = PlanetTerrain.TerrainZMin, sizeX = PlanetTerrain.TerrainSizeX, sizeZ = PlanetTerrain.TerrainSizeZ; // Границы карты.
            for (int j = 0; j < res; j++) // По Z.
            {
                float z = zMin + (j + 0.5f) / res * sizeZ; // Мировая Z.
                for (int i = 0; i < res; i++) // По X.
                {
                    float x = xMin + (i + 0.5f) / res * sizeX; // Мировая X.
                    float terrainY = planet != null ? planet.SampleTerrainHeight(x, z) : 0f; // Высота суши/дна.
                    float depth = Mathf.Max(0f, WaterLevel - terrainY); // Глубина воды в точке (0 на суше/у берега).
                    float foam = 1f - Mathf.SmoothStep(0f, 32f, depth); // Пена/прибой: 1 у линии берега → 0 на глубине 32 м (2–3 текселя маски — читаемая полоса прибоя).
                    float shallow = 1f - Mathf.SmoothStep(0f, 90f, depth); // Отмель: 1 у берега → 0 на глубине 90 м.
                    float edge = Mathf.Min(Mathf.Min(x - xMin, xMin + sizeX - x), Mathf.Min(z - zMin, zMin + sizeZ - z)); // До края Terrain.
                    float fade = Mathf.SmoothStep(0f, 240f, edge); // У кромки карты маска гаснет (бесшовный переход в глубокий океан).
                    byte r = (byte)Mathf.RoundToInt(Mathf.Clamp01(foam * fade) * 255f); // Пена.
                    byte g = (byte)Mathf.RoundToInt(Mathf.Clamp01(shallow * fade) * 255f); // Мелководье.
                    px[j * res + i] = new Color32(r, g, 0, 255); // RGBA32.
                }
            }
            tex.SetPixels32(px); tex.Apply(true, false); // С мип-уровнями.
            return tex; // Готово.
        }

        void OnDestroy()
        {
            if (OceanMaterial != null) Destroy(OceanMaterial); // Рантайм-материал.
            if (NormalMap != null) Destroy(NormalMap); // Текстуры.
            if (ShoreMask != null) Destroy(ShoreMask); // Маска.
            if (_mesh != null) Destroy(_mesh); // Меш.
        }
    }
}
