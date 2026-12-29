using System.Collections.Generic; // Нужен для Dictionary и List.
using UnityEngine; // Базовые типы Unity.
using UnityEngine.Rendering; // Нужно для ShadowCastingMode у renderer'ов.
using UnityEngine.UI; // Нужно для UI-компонентов (Text, Image, RectTransform).

namespace LunarVan // Общее пространство имён игры.
{
    /// <summary>Номера слоёв. Мы используем пользовательские слои 6–11, чтобы маски физики и камеры были предсказуемыми.</summary>
    public static class Layers
    {
        public const int Default = 0; // Слой по умолчанию (камера радара его не рисует — исключает случайные детали кузова/эффектов).
        public const int Terrain = 6; // Слой чанков планеты и дороги.
        public const int Water = 4; // v1.15: встроенный слой воды Unity (используется SphereCast орбитальной камеры наблюдателя).
        public const int Player = 8; // Слой персонажа: его коллайдер не должен мешать его же капсульному касту.
        public const int Interactable = 9; // Слой интерактивных объектов (капсулы, терминалы, чекпоинты).
        public const int Van = 10; // Слой фургона и его частей.
        public const int Prop = 11; // Слой декораций и подобранных предметов.
        public const int Step = 12; // Слой ступеней/трапа фургона: по ним можно ходить (прилипание к земле), но не блокируют проход.
        public const int StormParticles = 17; // v0.73: отдельный слой частиц бури/молний (камера ретро-радара его не рисует — без зелёных квадратов).
        public const int CabinSolid = 18; // v1.37: твёрдые коллайдеры кресел и торпедо внутри салона (для скольжения персонажа в салоне, не мешают внешним маскам).
        public const int SmallDetails = 28; // v1.36: мелкие детали/кристаллы — дальность 80/110/160/230 м (не ближе 80 м).
        public const int LargeLandmarks = 29; // v1.53: крупные скалы/валуны/деревья/ориентиры — без дистанционного отсечения (15000 м, до дальней плоскости камеры).
        public const int Weather = StormParticles; // Устаревший псевдоним для совместимости (v0.70); используйте StormParticles.
        public const int Window = 13; // Слой интерактивных бронеокон/шторок: только для Raycast взаимодействия (триггерные коллайдеры).
        public const int Workbench = 14; // Слой интерактивного верстака внутри броневика: только для Raycast взаимодействия.
        public const int Cockpit = 15; // Слой механических кнопок/тумблеров приборной панели (Raycast ЛКМ из кресла, v0.21).
        public const int WheelBody = 16; // v0.50: слой коллайдеров колёс (шины) — сталкиваются с пешим игроком, игнорируют кузов/рельеф/подвеску.
        public const int Preview = 30; // Слой сцены предпросмотра персонажа в рюкзаке: виден только камере предпросмотра.
    }

    /// <summary>Фабрика материалов и объектов, создаваемых во время игры.</summary>
    public static class RuntimeKit
    {
        static readonly Dictionary<string, Material> MatCache = new Dictionary<string, Material>(); // Кэш материалов, чтобы не плодить копии.
        static Shader _litShader; // Ссылка на шейдер URP Lit — ищем один раз.
        static Texture2D _kenneyColormap; // Палитра Kenney Car Kit, нужна для колёс.
        static Font _uiFont; // Общий шрифт интерфейса (системный, с кириллицей).
        static readonly Dictionary<string, Sprite> IconCache = new Dictionary<string, Sprite>(); // Кэш иконок предметов.

        // Возвращает иконку предмета из Resources/Prototype/Icons (или заглушку unknown).
        public static Sprite IconSprite(string id)
        {
            if (string.IsNullOrEmpty(id)) id = "unknown"; // Нет id — заглушка.
            if (id == "board") id = "planks"; // Старое имя досок.
            if (IconCache.TryGetValue(id, out Sprite cached)) return cached; // Уже загружали.
            Texture2D tex = Resources.Load<Texture2D>("Prototype/Icons/" + id); // Грузим PNG как текстуру.
            if (tex == null) // Иконки нет.
            {
                if (id != "unknown") return IconSprite("unknown"); // Пробуем заглушку.
                return null; // Даже заглушки нет.
            }
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f); // Создаём спрайт из текстуры.
            sp.name = "Icon_" + id; // Имя для отладки.
            IconCache[id] = sp; // В кэш.
            return sp; // Отдаём.
        }

        // Возвращает общий шрифт UI; создаётся один раз.
        public static Font UiFont()
        {
            if (_uiFont != null) return _uiFont; // Уже создан.
            _uiFont = Resources.Load<Font>("Prototype/Fonts/BoldPixels"); // Пиксельный шрифт BoldPixels (YukiPixels, CC BY-SA 4.0, кириллица).
            if (_uiFont == null) _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // Запасной встроенный шрифт, если файл шрифта не найден.
            return _uiFont; // Отдаём.
        }

        static Texture2D _softSparkTex; // v0.82: мягкая круглая текстура искры (radial alpha).
        static Material _softSparkSharedMat; // v0.82: общий материал искр с круглой текстурой.

        // v0.82: мягкая круглая текстура искры (белое ядро → плавный спад альфы к 0 на краях) — исключает квадратные частицы.
        public static Texture2D SoftSparkTexture()
        {
            if (_softSparkTex != null) return _softSparkTex; // Уже создана.
            const int n = 64; // 64×64 достаточно для мелкой искры 0.02 м.
            _softSparkTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "SoftSparkDot", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[n * n]; // Пиксели.
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f; float r = Mathf.Sqrt(u * u + v * v); // -1..1 от центра.
                float d = Mathf.Clamp01(1f - r); float falloff = d * d * (3f - 2f * d); // Плавный радиальный спад к 0 на краю (без квадрата).
                float core = Mathf.Pow(Mathf.Clamp01(1f - r * 1.5f), 1.5f); // Яркое круглое ядро.
                px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(falloff * 0.85f + core * 0.35f)); // Белая текстура, форму задаёт альфа.
            }
            _softSparkTex.SetPixels(px); _softSparkTex.Apply(true, false); // Мип-карты для мягкого сглаживания.
            return _softSparkTex;
        }

        // v0.82: материал искр с принудительно назначенной мягкой круглой текстурой (Sprites/Default или URP Particles/Unlit, аддитивно/прозрачно).
        public static Material SoftSparkMaterial(string materialName = null)
        {
            bool shared = string.IsNullOrEmpty(materialName); // Без имени — общий кэшированный материал.
            if (shared && _softSparkSharedMat != null) return _softSparkSharedMat;
            Texture2D tex = SoftSparkTexture(); // Круглая текстура.
            Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit"); if (sh == null) sh = Shader.Find("Standard");
            Material m = new Material(sh) { name = string.IsNullOrEmpty(materialName) ? "SoftSparkMat" : materialName, enableInstancing = true };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex); // Основная текстура спрайта/частицы.
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex); // URP BaseMap.
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white); // Цвет задают частицы (startColor).
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (sh != null && sh.name.Contains("Particles")) // Для URP Particles/Unlit — прозрачный аддитивный режим без записи глубины.
            {
                if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
                if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
                if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.DisableKeyword("_ALPHATEST_ON"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)RenderQueue.Transparent + 20;
            }
            if (shared) _softSparkSharedMat = m; // В кэш.
            return m; // Готово.
        }

        // Возвращает шейдер URP Lit, а если его нет — запасной шейдер, чтобы игра не падала.
        public static Shader LitShader()
        {
            if (_litShader == null) _litShader = Shader.Find("Universal Render Pipeline/Lit"); // Ищем стандартный lit-шейдер URP.
            // v1.63: в собранном билде Shader.Find может не найти шейдер — берём его из рабочего материала персонажа в Resources.
            if (_litShader == null) { Material fallbackMat = Resources.Load<Material>("Prototype/Character/Materials/Mat_Suit_Jacket"); if (fallbackMat != null) _litShader = fallbackMat.shader; }
            if (_litShader == null) { Material fbGlass = Resources.Load<Material>("Prototype/Character/Materials/Mat_Helmet_Visor"); if (fbGlass != null) _litShader = fbGlass.shader; }
            if (_litShader == null) _litShader = Shader.Find("Sprites/Default"); // Аварийный запасной вариант.
            return _litShader; // Отдаём найденный шейдер.
        }

        // Создаёт прозрачный стеклянный материал (v0.59: URP Lit Transparent — стекло ловит блики, Reflection Probes и свет салона).
        public static Material Glass(string key, Color color, float alpha = 0.18f)
        {
            if (MatCache.TryGetValue(key, out Material cached) && cached != null) return cached; // Кэш.
            Shader lit = Shader.Find("Universal Render Pipeline/Lit"); // URP Lit: прозрачность + спекуляр/отражения проб.
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Unlit"); // Запасной вариант.
            if (lit == null) lit = Shader.Find("Sprites/Default"); // Аварийный вариант.
            Material m = new Material(lit) { name = key }; // Новый материал.
            Color c = new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha)); // Цвет стекла с прозрачностью.
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); // URP цвет.
            if (m.HasProperty("_Color")) m.SetColor("_Color", c); // Запасной цвет.
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.15f); // Лёгкая металличность — отражения как у тонированного стекла.
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.93f); // Глянцевое стекло.
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f); // Surface = Transparent.
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f); // Blend = Alpha.
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); // Источник — альфа.
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); // Цель — 1−альфа.
            if (m.HasProperty("_SrcBlendAlpha")) m.SetInt("_SrcBlendAlpha", (int)BlendMode.One); // Альфа-канал источника.
            if (m.HasProperty("_DstBlendAlpha")) m.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha); // Альфа-канал цели.
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f); // Не пишем глубину.
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); // Ключ прозрачности URP.
            m.SetOverrideTag("RenderType", "Transparent"); // Тег прозрачного рендера.
            m.renderQueue = (int)RenderQueue.Transparent; // Очередь прозрачных объектов.
            m.SetShaderPassEnabled("DepthOnly", false); // Без DepthOnly-прохода, чтобы стекло не перекрывало сцену.
            m.SetShaderPassEnabled("DepthNormals", false); // Без DepthNormals-прохода.
            MatCache[key] = m; // В кэш.
            return m; // Готово.
        }

        // Создаёт (или достаёт из кэша) URP Lit материал с заданным цветом, металличностью и гладкостью.
        public static Material Lit(string key, Color color, float metallic = 0f, float smoothness = 0.25f, Color? emission = null)
        {
            if (MatCache.TryGetValue(key, out Material cached) && cached != null) return cached; // Если материал уже есть — возвращаем его.
            Material m = new Material(LitShader()) { name = key }; // Создаём новый материал.
            m.enableInstancing = true; // GPU Instancing для повторяющихся объектов (деревья, камни, кристаллы, декор, руины).
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color); // Основной цвет в URP.
            if (m.HasProperty("_Color")) m.SetColor("_Color", color); // Запасной вариант для старого шейдера.
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); // Металличность.
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness); // Гладкость (блики).
            if (emission.HasValue) // Если нужен «светящийся» материал (маяки, фары, подсветка).
            {
                m.EnableKeyword("_EMISSION"); // Включаем emission-ключ.
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value); // Задаём цвет свечения.
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission; // Помечаем свечение как реальное (актуальное имя флага в Unity 6).
            }
            PbrTextures.Apply(m, key); // v0.59: PBR-карты (Albedo/Normal/Metallic-Smoothness/AO) для броневика/салона/скафандра по ключу материала.
            MatCache[key] = m; // Кладём в кэш.
            return m; // Возвращаем готовый материал.
        }

        // Материал колёс Kenney: URP Lit с текстурой colormap из Car Kit.
        public static Material KenneyWheelMaterial()
        {
            const string key = "KenneyWheel"; // Ключ кэша.
            if (MatCache.TryGetValue(key, out Material cached) && cached != null) return cached; // Уже создавали — возвращаем.
            if (_kenneyColormap == null) _kenneyColormap = Resources.Load<Texture2D>("Prototype/Kenney/CarKit/Textures/colormap"); // Грузим палитру из Resources.
            Material m = Lit(key, Color.white, 0f, 0.2f); // Берём базовый белый материал.
            if (_kenneyColormap != null) // Если палитра нашлась.
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", _kenneyColormap); // Назначаем текстуру в URP.
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", _kenneyColormap); // И в старое свойство.
            }
            return m; // Отдаём материал.
        }

        // v0.58: безопасное уничтожение объекта в Play Mode и Edit Mode (при Editor-запекании сцен/префабов).
        public static void DestroySafe(Object o)
        {
            if (o == null) return; // Уже нет.
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); // По режиму.
        }

        // Создаёт примитив Unity (куб, сферу, цилиндр, квад) с нужным материалом, слоем и (опционально) без коллайдера.
        public static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale,
            Material mat, int layer = 0, bool collider = true, float smoothness = 0.25f, Vector3? localEuler = null)
        {
            GameObject go = GameObject.CreatePrimitive(type); // Создаём стандартный примитив.
            go.name = name; // Имя для иерархии.
            go.transform.SetParent(parent, false); // Делаем дочерним, сохраняя локальные координаты.
            go.transform.localPosition = localPos; // Ставим локальную позицию.
            go.transform.localScale = localScale; // Задаём масштаб.
            if (localEuler.HasValue) go.transform.localEulerAngles = localEuler.Value; // При необходимости поворачиваем.
            Renderer r = go.GetComponent<Renderer>(); // Берём рендерер.
            if (r != null) // Если рендерер есть.
            {
                r.sharedMaterial = mat; // Назначаем материал (sharedMaterial — без создания копии).
                r.shadowCastingMode = ShadowCastingMode.On; // Включаем отбрасывание теней.
            }
            if (!collider) // Если коллайдер не нужен.
            {
                Collider c = go.GetComponent<Collider>(); // Находим стандартный коллайдер примитива.
                if (c != null) DestroySafe(c); // Убираем его (в Play Mode уничтожится в конце кадра, в Edit Mode — сразу).
            }
            SetLayer(go, layer); // Назначаем слой всему поддереву.
            return go; // Возвращаем созданный объект.
        }

        // Рекурсивно назначает слой объекту и всем его детям.
        public static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer; // Сам объект.
            foreach (Transform child in go.transform) SetLayer(child.gameObject, layer); // И все потомки.
        }

        // Заменяет тяжёлые MeshCollider в декоративном объекте на простые примитивные коллайдеры (Box/Capsule/Sphere)
        // по локальным габаритам меша. Коллайдеры не удаляются бесследно — физика объекта сохраняется, но считается дешевле.
        public static int ReplaceMeshCollidersWithPrimitives(GameObject root)
        {
            if (root == null) return 0; // Нет объекта.
            MeshCollider[] meshes = root.GetComponentsInChildren<MeshCollider>(true); // Все MeshCollider в поддереве.
            int replaced = 0; // Счётчик замен.
            for (int i = 0; i < meshes.Length; i++) // По MeshCollider.
            {
                MeshCollider mc = meshes[i]; if (mc == null) continue; // Пропускаем.
                GameObject go = mc.gameObject; // Объект коллайдера.
                MeshFilter mf = go.GetComponent<MeshFilter>(); // Меш объекта.
                Bounds lb; string meshName = go.name.ToLowerInvariant(); // Локальные габариты и имя для выбора формы.
                if (mf != null && mf.sharedMesh != null) { lb = mf.sharedMesh.bounds; meshName = mf.sharedMesh.name.ToLowerInvariant(); } // Габариты меша.
                else // Меша нет — оцениваем по рендереру и масштабу.
                {
                    Renderer r = go.GetComponent<Renderer>(); if (r == null) { DestroySafe(mc); continue; } // Нечего измерять.
                    Vector3 ls = go.transform.lossyScale; // Масштаб.
                    Vector3 size = new Vector3(r.bounds.size.x / Mathf.Max(0.001f, Mathf.Abs(ls.x)), r.bounds.size.y / Mathf.Max(0.001f, Mathf.Abs(ls.y)), r.bounds.size.z / Mathf.Max(0.001f, Mathf.Abs(ls.z))); // Локальный размер.
                    lb = new Bounds(Vector3.zero, size); // Локальные габариты.
                }
                DestroySafe(mc); // Убираем тяжёлый MeshCollider.
                if (meshName.Contains("crystal") || meshName.Contains("sphere") || meshName.Contains("ball")) // Круглые/кристальные объекты.
                {
                    SphereCollider sc = go.AddComponent<SphereCollider>(); // Простой шар.
                    sc.center = lb.center; sc.radius = Mathf.Max(0.01f, Mathf.Max(lb.extents.x, Mathf.Max(lb.extents.y, lb.extents.z))); // Центр и радиус.
                }
                else if (meshName.Contains("cylinder") || meshName.Contains("capsule") || meshName.Contains("barrel") || meshName.Contains("tank")) // Вытянутые круглые объекты.
                {
                    CapsuleCollider cc = go.AddComponent<CapsuleCollider>(); // Капсула.
                    cc.center = lb.center; cc.radius = Mathf.Max(0.01f, Mathf.Max(lb.extents.x, lb.extents.z)); cc.height = Mathf.Max(cc.radius * 2f, lb.size.y); cc.direction = lb.size.y >= lb.size.x && lb.size.y >= lb.size.z ? 1 : (lb.size.x >= lb.size.z ? 0 : 2); // Параметры.
                }
                else // Остальное — коробка по габаритам.
                {
                    BoxCollider bc = go.AddComponent<BoxCollider>(); // Коробка.
                    bc.center = lb.center; bc.size = Vector3.Max(lb.size, Vector3.one * 0.01f); // Центр и размер.
                }
                replaced++; // Успешная замена.
            }
            return replaced; // Сколько заменили.
        }

        // Помечает объект и всех его потомков как Static (неподвижное окружение: статическая батчировка/куллинг).
        public static void MarkStaticTree(GameObject root)
        {
            if (root == null) return; // Нет объекта.
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) // Всё поддерево.
            {
                // v0.23: корень кристаллической жилы остаётся Static (декор), а её кристаллы динамические (тряска/откол/масштаб).
                if (t.gameObject != root && t.GetComponentInParent<CrystalVein>() != null) { t.gameObject.isStatic = false; continue; }
                // Парящие камни (FloatBob): корневой фрейм с коллайдером статичен, а покачивающийся визуал BobRoot — динамический.
                if (t.GetComponentInParent<FloatBob>() != null) { t.gameObject.isStatic = false; continue; }
                t.gameObject.isStatic = true; // Статичный объект.
            }
        }

        // Создаёт пустой объект-контейнер.
        public static GameObject Empty(string name, Transform parent, Vector3 localPos = default)
        {
            GameObject go = new GameObject(name); // Новый пустой GameObject.
            go.transform.SetParent(parent, false); // В иерархию.
            go.transform.localPosition = localPos; // Локальная позиция.
            return go; // Возвращаем.
        }

        // Создаёт объект с готовым мешем (используется для дороги, капсул, стрелок и т. п.).
        public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material mat, int layer = 0, bool addCollider = false)
        {
            GameObject go = new GameObject(name); // Пустой объект.
            go.transform.SetParent(parent, false); // В иерархию.
            go.layer = layer; // Слой.
            MeshFilter mf = go.AddComponent<MeshFilter>(); // Компонент, хранящий меш.
            mf.sharedMesh = mesh; // Назначаем меш.
            MeshRenderer mr = go.AddComponent<MeshRenderer>(); // Компонент отрисовки.
            mr.sharedMaterial = mat; // Материал.
            if (addCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh; // При необходимости добавляем коллайдер по мешу.
            return go; // Возвращаем объект.
        }

        /// <summary>Загружает и мгновенно создаёт low-poly модель Kenney из Resources, заменяя материалы на URP-совместимые.</summary>
        public static GameObject Kenney(string folder, string model, Transform parent, Vector3 localPos, float scale, Quaternion? localRot = null, bool wheel = false)
        {
            string path = $"Prototype/Kenney/{folder}/Models/{model}"; // Путь внутри Resources без расширения .fbx.
            GameObject prefab = Resources.Load<GameObject>(path); // Загружаем префаб модели.
            if (prefab == null) return Empty($"MISSING_{model}", parent, localPos); // Если модели нет — создаём пустышку, чтобы не падать.
            GameObject go = Object.Instantiate(prefab, parent); // Инстанциируем модель.
            go.name = model; // Красивое имя.
            go.transform.localPosition = localPos; // Локальная позиция.
            go.transform.localRotation = localRot ?? Quaternion.identity; // Локальный поворот.
            go.transform.localScale = Vector3.one * scale; // Масштаб.
            go.layer = Layers.Prop; // Слой декораций.
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true)) // Проходим по всем рендерерам модели.
            {
                Material[] source = r.sharedMaterials; // Запоминаем исходные материалы.
                Material[] replacement = new Material[source.Length]; // Готовим массив замен.
                for (int i = 0; i < source.Length; i++) // По каждому материалу.
                {
                    replacement[i] = wheel ? KenneyWheelMaterial() : RemapKenneyMaterial(source[i]); // Колёса — по палитре, остальное — по цвету/имени.
                }
                r.sharedMaterials = replacement; // Назначаем URP-материалы.
                r.shadowCastingMode = ShadowCastingMode.On; // Включаем тени.
            }
            return go; // Возвращаем созданный объект.
        }

        // Подбирает URP-материал для материала из FBX Kenney: сохраняет явные цвета, серые/белые заменяет палитрой по имени.
        static Material RemapKenneyMaterial(Material source)
        {
            string sname = source != null ? source.name.ToLowerInvariant() : "unknown"; // Имя исходного материала в нижнем регистре.
            Color c = Color.white; // Цвет по умолчанию.
            if (source != null) // Если исходный материал есть.
            {
                if (source.HasProperty("_BaseColor")) c = source.GetColor("_BaseColor"); // URP-цвет.
                else if (source.HasProperty("_Color")) c = source.GetColor("_Color"); // Старый цвет.
            }
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b)); // Максимальная компонента цвета.
            float min = Mathf.Min(c.r, Mathf.Min(c.g, c.b)); // Минимальная компонента.
            bool colorful = (max - min) > 0.16f; // Насыщенный ли цвет (не серый/белый).
            if (!colorful) // Если цвет серый/белый, выбираем цвет из палитры по ключевым словам в имени.
            {
                int h = StableHash(sname); // Стабильный хэш имени.
                Color[] palette = { new Color(0.86f, 0.82f, 0.74f), new Color(0.86f, 0.47f, 0.22f), new Color(0.27f, 0.46f, 0.62f), new Color(0.36f, 0.39f, 0.43f), new Color(0.58f, 0.62f, 0.66f), new Color(0.16f, 0.18f, 0.21f) }; // Тёплая low-poly палитра.
                if (sname.Contains("rock") || sname.Contains("stone") || sname.Contains("meteor")) c = new Color(0.44f, 0.42f, 0.40f); // Камни — серо-коричневые.
                else if (sname.Contains("crystal")) c = new Color(0.35f, 0.78f, 0.82f); // Кристаллы — бирюзовые.
                else if (sname.Contains("glass") || sname.Contains("window") || sname.Contains("solar")) c = new Color(0.10f, 0.20f, 0.34f); // Стекло/солнечные панели — тёмно-синие.
                else if (sname.Contains("dark") || sname.Contains("black") || sname.Contains("rubber")) c = palette[5]; // Тёмные детали.
                else c = palette[h % palette.Length]; // Иначе — цвет из палитры по хэшу.
            }
            string key = "Kenney_" + sname + "_" + ColorUtility.ToHtmlStringRGB(c); // Ключ кэша материала.
            Color? em = (sname.Contains("crystal") || sname.Contains("light") || sname.Contains("glow")) ? c * 0.6f : (Color?)null; // Светящиеся детали.
            return Lit(key, c, 0.05f, 0.22f, em); // Возвращаем URP-материал.
        }

        // Простой стабильный строковый хэш (чтобы цвет не зависел от запуска).
        public static int StableHash(string s)
        {
            unchecked // Переполнение допустимо.
            {
                int h = 23; // Начальное значение.
                foreach (char ch in s) h = h * 31 + ch; // Полиномиальный хэш.
                return h & 0x7fffffff; // Делаем неотрицательным.
            }
        }

        // Создаёт дочерний объект и возвращает его Transform — короткая запись для сцены.
        public static Transform Child(string name, Transform parent, Vector3 localPos, Quaternion? localRot = null)
        {
            GameObject go = Empty(name, parent, localPos); // Создаём пустышку.
            if (localRot.HasValue) go.transform.localRotation = localRot.Value; // Назначаем поворот, если передан.
            return go.transform; // Возвращаем трансформ.
        }

        // Рисует простую UI-панель (Image) и возвращает её RectTransform.
        public static RectTransform UiPanel(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image)); // Создаём объект с RectTransform и Image.
            go.transform.SetParent(parent, false); // В родительский Canvas.
            RectTransform rt = go.GetComponent<RectTransform>(); // Берём RectTransform.
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot; // Настройки якорей.
            rt.anchoredPosition = anchoredPos; rt.sizeDelta = size; // Позиция и размер.
            go.GetComponent<Image>().color = color; // Цвет фона.
            return rt; // Возвращаем для дальнейшей настройки/добавления текста.
        }

        // Создаёт UI-текст с заданным шрифтом, размером, цветом и выравниванием.
        public static Text UiText(string name, Transform parent, string content, Font font, int fontSize, Color color, TextAnchor anchor,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, bool shadow = false)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text)); // Объект с RectTransform и Text.
            go.transform.SetParent(parent, false); // В родителя.
            RectTransform rt = go.GetComponent<RectTransform>(); // RectTransform.
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; // Якоря.
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax; // Отступы относительно якорей.
            Text t = go.GetComponent<Text>(); // Компонент текста.
            t.font = font; // Шрифт.
            t.fontSize = fontSize; // Размер.
            t.color = color; // Цвет.
            t.alignment = anchor; // Выравнивание.
            t.text = content; // Содержимое.
            t.horizontalOverflow = HorizontalWrapMode.Wrap; // Перенос по словам.
            t.verticalOverflow = VerticalWrapMode.Overflow; // Не обрезаем текст.
            t.raycastTarget = false; // Текст не должен ловить клики.
            if (shadow) // Если нужна тень для читаемости на фоне космоса.
            {
                Shadow sh = go.AddComponent<Shadow>(); // Компонент тени.
                sh.effectColor = new Color(0f, 0f, 0f, 0.75f); // Чёрная полупрозрачная тень.
                sh.effectDistance = new Vector2(1.5f, -1.5f); // Смещение тени.
            }
            return t; // Возвращаем текст.
        }
    }
}
