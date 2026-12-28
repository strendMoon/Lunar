using System.Collections.Generic; // List, Dictionary.
using UnityEngine; // GameObject, Transform, Renderer, Material, Bounds, LODGroup, Light.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.45: точечное подключение 6 стилизованных ретро-sci-fi моделей окружения из Blender (Assets/Models/Environment/*.fbx →
    /// Resources/Prototype/Environment/*.prefab) к спавнерам карты: деревья (AlienTree_01/02), кристальные жилы и друзы
    /// (CrystalVein_Cluster: RockBase/Core/Shard_0..3), маячки (RoadBeacon), почтоматы (PostTerminal), ящики бокового лута (LootCrate).
    /// Подменяется только визуал: старые примитивы скрываются через SetActive(false) (имена/Transform-иерархия сохраняются),
    /// коллайдеры, DecorTag, LODGroup, свет, PulseGlow, CrystalVein (прочность/откол/сеть), награды и координаты не меняются.
    /// Материалы новых моделей — общие URP Lit с enableInstancing (GPU Instancing); на Dress*-объектах они дополнительно
    /// переиспользуют уже существующие общие материалы шага 3, чтобы не раздувать число уникальных материалов мира.
    /// </summary>
    public partial class WorldBootstrap
    {
        public const string EnvPrefabDir = "Prototype/Environment/"; // Префабы ассетов окружения в Resources.
        public const string EnvMaterialDir = "Prototype/Environment/Materials/"; // Материалы Env* в Resources.
        public const string ResPrefabDir = "Prototype/Resources/"; // v0.69: префабы детализированных ресурсов/лута (Res*).

        // Публичная статистика v0.45 (для тестов/лога).
        public int EnvModelBoundCount { get; private set; } // Сколько моделей реально подключено.
        public int EnvModelTreeCount { get; private set; } // Деревья AlienTree_01/02.
        public int EnvModelBushCount { get; private set; } // v0.64: споровые кусты AlienBush_01.
        public int EnvModelCrystalCount { get; private set; } // Кристальные кластеры CrystalVein_Cluster.
        public int EnvModelBeaconCount { get; private set; } // Маячки RoadBeacon.
        public int EnvModelTerminalCount { get; private set; } // Почтоматы PostTerminal.
        public int EnvModelCrateCount { get; private set; } // Ящики лута LootCrate.
        public int EnvModelLegacyHiddenCount { get; private set; } // Сколько старых визуальных объектов скрыто.
        public int EnvModelRendererCount { get; private set; } // Сколько рендереров в новых моделях.
        public int ResourceModelBoundCount { get; private set; } // v0.69: сколько ресурсов/обломков получило детализированную модель.

        static Dictionary<string, GameObject> _envPrefabCache; // Кэш префабов окружения (Resources.Load).
        static Dictionary<string, GameObject> _resPrefabCache; // v0.69: кэш префабов ресурсов/лута (Resources.Load).
        static Dictionary<string, Material> _envMaterialCache; // Кэш материалов Env* (Resources.Load).
        int _envTreeCounter; // Чередование вариантов дерева AlienTree_01/02.

        // Сброс статистики перед пересборкой мира (вызывается из BuildExpedition).
        void ResetEnvironmentModelStats()
        {
            EnvModelBoundCount = EnvModelTreeCount = EnvModelBushCount = EnvModelCrystalCount = EnvModelBeaconCount = EnvModelTerminalCount = EnvModelCrateCount = 0; // Счётчики.
            EnvModelLegacyHiddenCount = EnvModelRendererCount = ResourceModelBoundCount = 0; _envTreeCounter = 0; // Сброс.
        }

        // ——— Загрузка ресурсов и общие помощники ———
        static GameObject EnvPrefab(string name)
        {
            if (_envPrefabCache == null) _envPrefabCache = new Dictionary<string, GameObject>(); // Кэш.
            if (_envPrefabCache.TryGetValue(name, out GameObject cached) && cached != null) return cached; // Уже загружен.
            GameObject p = Resources.Load<GameObject>(EnvPrefabDir + name); // Префаб из Resources.
            _envPrefabCache[name] = p; // Запоминаем (даже null, чтобы не искать повторно).
            return p;
        }

        public static GameObject LoadResourcePrefab(string name) { return ResPrefab(name); } // v0.69: доступ для CrystalVein/HandItemModels (кэш Resources.Load).

        static GameObject ResPrefab(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_resPrefabCache == null) _resPrefabCache = new Dictionary<string, GameObject>();
            if (_resPrefabCache.TryGetValue(name, out GameObject cached) && cached != null) return cached;
            GameObject p = Resources.Load<GameObject>(ResPrefabDir + name);
            _resPrefabCache[name] = p;
            return p;
        }

        // v0.69: id предмета/ресурса → имя префаба Prototype/Resources/* (детализированные меши Blender).
        public static string ResourceModelForId(string id)
        {
            switch (id)
            {
                case "crystal": return "CrystalShard";
                case "metal_scrap": case "electronics": return "TechScrap";
                case "energy_cell": case "power_battery": return "EnergyCell";
                case "rad_filter": case "air_filter": return "AirFilter";
                case "cassette": case "tape": return "Cassette";
                case "ice": return "IceChunk";
                case "planks": return "PlankBundle";
                case "polymer": return "PolymerRoll";
                default: return "";
            }
        }

        static Material EnvMat(string name)
        {
            if (string.IsNullOrEmpty(name)) return null; // Нет имени.
            if (_envMaterialCache == null) _envMaterialCache = new Dictionary<string, Material>(); // Кэш.
            if (_envMaterialCache.TryGetValue(name, out Material cached) && cached != null) return cached; // Уже загружен.
            Material m = Resources.Load<Material>(EnvMaterialDir + name); // Материал Env* из Resources.
            _envMaterialCache[name] = m; // Запоминаем.
            return m;
        }

        static Transform FindDeepEnv(Transform root, string name)
        {
            if (root == null) return null; // Нет корня.
            if (root.name == name) return root; // Совпадение.
            for (int i = 0; i < root.childCount; i++) { Transform r = FindDeepEnv(root.GetChild(i), name); if (r != null) return r; } // Рекурсивно.
            return null; // Не найдено.
        }

        static Renderer RendererDeep(Transform root, string name)
        {
            Transform t = FindDeepEnv(root, name); if (t == null) return null; // Нет узла.
            Renderer r = t.GetComponent<Renderer>(); if (r == null) r = t.GetComponentInChildren<Renderer>(true); // Рендерер на узле или ближайшем потомке.
            return r; // Готово.
        }

        static Material MatDeep(Transform root, string name)
        {
            Renderer r = RendererDeep(root, name); return r != null ? r.sharedMaterial : null; // Материал по имени узла.
        }

        // Активные рендереры геометрии поддерева (без частиц/линий/трейлов).
        static Renderer[] ActiveVisualRenderers(Transform root)
        {
            if (root == null) return new Renderer[0]; // Нет корня.
            Renderer[] raw = root.GetComponentsInChildren<Renderer>(false); List<Renderer> list = new List<Renderer>(); // Только активные.
            for (int i = 0; i < raw.Length; i++) { Renderer r = raw[i]; if (r == null) continue; if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; list.Add(r); } // Фильтр.
            return list.ToArray(); // Результат.
        }

        static bool TryVisualBounds(Renderer[] rs, out Bounds b)
        {
            b = new Bounds(); bool has = false; // Аккумулятор.
            if (rs != null) for (int i = 0; i < rs.Length; i++) { Renderer r = rs[i]; if (r == null) continue; if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds); } // Объединяем габариты.
            return has && b.size.y > 0.001f; // Валидные габариты.
        }

        // Перевод мировых габаритов в локальное пространство родителя (8 углов → AABB), корректно при повороте на Y.
        static Bounds BoundsInLocal(Transform parent, Bounds world)
        {
            Vector3 c = world.center, e = world.extents; Bounds res = new Bounds(); bool has = false; // Аккумулятор.
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z); // Угол.
                Vector3 lp = parent.InverseTransformPoint(corner); // В локальные координаты.
                if (!has) { res = new Bounds(lp, Vector3.zero); has = true; } else res.Encapsulate(lp); // Накапливаем.
            }
            return res; // Габариты в локальном пространстве.
        }

        // Вписывает модель (локальное начало на грунте) в заданные мировые габариты старого визуала: масштаб по высоте + центр по XZ/низу.
        static void FitModelToBounds(Transform model, Bounds targetWorld)
        {
            if (model == null || model.parent == null) return; // Нет модели/родителя.
            Renderer[] rs = ActiveVisualRenderers(model); Bounds mbWorld; if (!TryVisualBounds(rs, out mbWorld)) return; // Габариты модели при текущем масштабе.
            Transform parent = model.parent; Bounds mbLocal = BoundsInLocal(parent, mbWorld); Bounds tgLocal = BoundsInLocal(parent, targetWorld); // В локальном пространстве родителя.
            float s = tgLocal.size.y / Mathf.Max(0.01f, mbLocal.size.y); if (float.IsNaN(s) || float.IsInfinity(s) || s <= 0.0001f) s = 1f; // Масштаб по высоте.
            model.localScale = model.localScale * s; // Равномерное масштабирование.
            model.localPosition = tgLocal.center - mbLocal.center * s; // Совмещаем центры габаритов.
        }

        // Заменяет материалы модели на общие материалы из карты (ключ — имя материала Env* из FBX/префаба).
        static void RemapEnvMaterials(Transform model, Dictionary<string, Material> map)
        {
            if (model == null || map == null || map.Count == 0) return; // Нечего менять.
            Renderer[] rs = model.GetComponentsInChildren<Renderer>(true); // Все рендереры модели.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null) continue; Material[] mats = r.sharedMaterials; if (mats == null || mats.Length == 0) continue; // Материалы.
                bool changed = false; // Изменилось ли.
                for (int k = 0; k < mats.Length; k++)
                {
                    Material m = mats[k]; if (m == null) continue; string nm = m.name; // Имя материала.
                    string bestKey = null; // Самый длинный подходящий ключ.
                    foreach (KeyValuePair<string, Material> kv in map)
                    {
                        if (kv.Value == null) continue; // Нет замены.
                        if (nm == kv.Key || nm.StartsWith(kv.Key)) { if (bestKey == null || kv.Key.Length > bestKey.Length) bestKey = kv.Key; } // Совпадение.
                    }
                    if (bestKey != null) { mats[k] = map[bestKey]; changed = true; } // Заменяем.
                }
                if (changed) r.sharedMaterials = mats; // Применяем.
            }
        }

        // Создаёт экземпляр префаба-модели под родителем (локальный ноль, слой Prop, без коллайдеров).
        static Transform SpawnEnvModel(GameObject prefab, Transform parent, string instanceName)
        {
            if (prefab == null || parent == null) return null; // Защита.
            GameObject inst = Object.Instantiate(prefab, parent, false); inst.name = instanceName; // Экземпляр.
            inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one; // Локальный ноль.
            RuntimeKit.SetLayer(inst, Layers.Prop); // Слой декора/физики (как у старых примитивов).
            return inst.transform; // Готово.
        }

        // Скрывает прямых детей с геометрией (старые визуальные примитивы), не трогая свет/маркеры без рендереров.
        static int HideDirectVisuals(Transform root)
        {
            if (root == null) return 0; int hidden = 0; List<Transform> snap = new List<Transform>(); // Снимок детей.
            for (int i = 0; i < root.childCount; i++) snap.Add(root.GetChild(i)); // Собираем.
            for (int i = 0; i < snap.Count; i++)
            {
                Transform c = snap[i]; if (c == null) continue; // Защита.
                if (c.GetComponentsInChildren<Renderer>(true).Length == 0) continue; // Свет/маркеры/пустышки не трогаем.
                if (c.gameObject.activeSelf) { c.gameObject.SetActive(false); hidden++; } // Скрываем визуал.
            }
            return hidden; // Сколько скрыто.
        }

        static int HideLegacyObject(Transform t)
        {
            if (t == null) return 0; if (!t.gameObject.activeSelf) return 0; t.gameObject.SetActive(false); return 1; // Скрыть и посчитать.
        }

        // Перенастраивает/создаёт LODGroup: LOD0 — все новые рендереры, LOD1 — упрощённый набор (строго меньше LOD0, ≥1), дальний порог 0.005 (без отсечения ближе 80 м).
        void SetEnvironmentLod(Transform root, float height, Renderer[] all, params Renderer[] simplified)
        {
            if (root == null) return; // Нет корня.
            List<Renderer> full = new List<Renderer>(); // Полный набор.
            if (all != null) for (int i = 0; i < all.Length; i++) { Renderer r = all[i]; if (r != null && !(r is ParticleSystemRenderer) && !(r is TrailRenderer) && !(r is LineRenderer) && !full.Contains(r)) full.Add(r); } // Фильтр/уникальность.
            if (full.Count < 2) return; // Одиночному рендереру LODGroup не нужен.
            List<Renderer> simple = new List<Renderer>(); // Упрощённый набор.
            if (simplified != null) for (int i = 0; i < simplified.Length; i++) { Renderer r = simplified[i]; if (r == null || !full.Contains(r) || simple.Contains(r)) continue; simple.Add(r); } // Только входящие в LOD0.
            if (simple.Count == 0) simple.Add(full[0]); // Хотя бы один основной.
            while (simple.Count >= full.Count) simple.RemoveAt(simple.Count - 1); // Упрощённый LOD строго легче полного.
            if (simple.Count == 0) return; // Нет упрощённого набора.
            LODGroup lg = root.GetComponent<LODGroup>(); if (lg == null) lg = root.gameObject.AddComponent<LODGroup>(); // Существующий или новый.
            if (lg == null) return; // Защита от дубликата/недоступности компонента.
            LOD[] lods = new LOD[2]; // Два уровня.
            lods[0] = new LOD(0.20f, full.ToArray()); // Полный силуэт.
            lods[1] = new LOD(0.005f, simple.ToArray()); // v1.36: упрощённый вдали; отсечение LODGroup не ближе 80 м.
            lg.SetLODs(lods); lg.RecalculateBounds(); lg.size = Mathf.Max(lg.size, height); lg.fadeMode = LODFadeMode.None; // Применяем.
        }

        void RegisterEnvModel(Transform model)
        {
            EnvModelBoundCount++; // Учтена модель.
            EnvModelRendererCount += ActiveVisualRenderers(model).Length; // Рендереры.
        }

        // =====================================================================================
        // 1. Деревья (AlienTree_01 / AlienTree_02): Flora_Tree_* (шаг 3), ForestTree_* и Landmark_GiantTree_* (биомы)
        // =====================================================================================
        bool BindEnvTree(Transform root, string prefabName)
        {
            GameObject prefab = EnvPrefab(prefabName); if (prefab == null || root == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(root); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого дерева.
            // Палитра дерева из старых общих материалов (сохраняем цвет кроны/свечения и не увеличиваем число материалов шага 3).
            Material trunkMat = MatDeep(root, "Trunk") ?? MatDeep(root, "TrunkMesh") ?? MatDeep(root, "Trunk0");
            Material canA = MatDeep(root, "CanopyA") ?? MatDeep(root, "Canopy_A");
            Material canB = MatDeep(root, "CanopyB") ?? canA;
            Material glowA = MatDeep(root, "GlowBulb") ?? MatDeep(root, "Detail0") ?? canB;
            Material glowB = MatDeep(root, "GlowBulbB") ?? glowA;
            Dictionary<string, Material> map = new Dictionary<string, Material> { { "EnvTreeBark", trunkMat }, { "EnvTreeCanopyA", canA }, { "EnvTreeCanopyB", canB }, { "EnvTreeGlowA", glowA }, { "EnvTreeGlowB", glowB } }; // Соответствие материалов.
            EnvModelLegacyHiddenCount += HideDirectVisuals(root); // Прячем старые примитивы ствола/крон/почек.
            Transform model = SpawnEnvModel(prefab, root, prefabName == "AlienTree_01" ? "AlienTreeModel_01" : "AlienTreeModel_02"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб под старое дерево + материалы.
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "Glow_B", "Branch_B" }; // Детали упрощённого LOD — узлы новой модели.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Trunk"), RendererDeep(model, "Canopy_A"), RendererDeep(model, "Canopy_B")); // LODGroup.
            EnvModelTreeCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 1b. v0.64: споровые кусты Flora_Bush_* → AlienBush_01 (стебли, слоистые шляпки Cap_A/Cap_B, светящиеся споры)
        // =====================================================================================
        bool BindEnvBush(Transform root)
        {
            GameObject prefab = EnvPrefab("AlienBush_01"); if (prefab == null || root == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(root); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого куста.
            Material leaf = MatDeep(root, "BushA") ?? _dBushTeal ?? MatDeep(root, "BushB"); Material leaf2 = MatDeep(root, "BushB") ?? leaf; // Старая палитра листвы (teal/violet).
            Material glow = MatDeep(root, "BudA") ?? _dGlowCyan; Material glow2 = MatDeep(root, "BudB") ?? glow; // Свечение спор.
            if (leaf == null) leaf = _dLeafCyan; if (leaf2 == null) leaf2 = leaf; if (glow == null) glow = _dGlowCyan; if (glow2 == null) glow2 = glow;
            Dictionary<string, Material> map = new Dictionary<string, Material> { { "EnvTreeBark", _dTrunk }, { "EnvTreeCanopyA", leaf }, { "EnvTreeCanopyB", leaf2 }, { "EnvTreeGlowA", glow }, { "EnvTreeGlowB", glow2 } }; // Материалы из общего набора карты.
            EnvModelLegacyHiddenCount += HideDirectVisuals(root); // Прячем старые шары куста.
            Transform model = SpawnEnvModel(prefab, root, "AlienBushModel"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб под старый куст + материалы.
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "Spore_Glow_B", "Cap_B" }; // Детали упрощённого LOD.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Stem"), RendererDeep(model, "Cap_A"), RendererDeep(model, "Spore_Glow_A")); // LODGroup.
            EnvModelBushCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 2. Декоративные друзы DressCrystal_* (шаг 3) — визуал CrystalVein_Cluster без компонента жилы
        // =====================================================================================
        bool BindEnvDressCrystal(Transform root)
        {
            GameObject prefab = ResPrefab("CrystalVein"); if (prefab == null || root == null) return false; // v0.69: новая друза из Assets/Models/Resources.
            Renderer[] legacy = ActiveVisualRenderers(root); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старой друзы.
            EnvModelLegacyHiddenCount += HideDirectVisuals(root); // Скрываем Mound/Core/Shard*.
            Transform model = SpawnEnvModel(prefab, root, "CrystalVeinClusterModel"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); // Масштаб/центр под старую друзу; материалы Res* с GPU Instancing уже на префабе.
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "Shard_3" }; // Мелкий осколок скрывается на упрощённом LOD.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "RockBase"), RendererDeep(model, "Core"), RendererDeep(model, "Shard_0")); // LODGroup.
            EnvModelCrystalCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 2b. Кристальные жилы (CrystalField_*, BigCrystal_*, RiftCrystal_*, гроты): подмена частей ДО CrystalVein.Initialize
        //     Возвращает true, если core/rockBase/segments заменены на узлы CrystalVein_Cluster (Core/RockBase/Shard_0..3).
        // =====================================================================================
        bool SwapCrystalVeinModel(Transform frame, ref Transform core, ref Transform rockBase, List<Transform> segments)
        {
            GameObject prefab = ResPrefab("CrystalVein"); if (prefab == null || frame == null || core == null) return false; // v0.69: новая жила из Assets/Models/Resources/CrystalVein.fbx.
            if (FindDeepEnv(prefab.transform, "Core") == null || FindDeepEnv(prefab.transform, "RockBase") == null || FindDeepEnv(prefab.transform, "Shard_0") == null) return false; // Неполный префаб — остаёмся на примитивах.
            List<Renderer> legacyRs = new List<Renderer>(); // Рендереры старых частей жилы.
            Renderer coreR = core.GetComponent<Renderer>(); if (coreR == null) coreR = core.GetComponentInChildren<Renderer>(true); if (coreR != null) legacyRs.Add(coreR); // Ядро.
            if (rockBase != null) { Renderer rr = rockBase.GetComponent<Renderer>(); if (rr == null) rr = rockBase.GetComponentInChildren<Renderer>(true); if (rr != null) legacyRs.Add(rr); } // Порода.
            if (segments != null) for (int i = 0; i < segments.Count; i++) { Transform s = segments[i]; if (s == null) continue; Renderer sr = s.GetComponent<Renderer>(); if (sr != null) legacyRs.Add(sr); } // Сегменты.
            Bounds lb; if (!TryVisualBounds(legacyRs.ToArray(), out lb)) return false; // Габариты старой жилы.
            Material legacyCoreMat = coreR != null ? coreR.sharedMaterial : null; // Цвет кристалла старой жилы.
            Transform model = SpawnEnvModel(prefab, frame, "CrystalVeinClusterModel"); if (model == null) return false; // Модель кластера.
            FitModelToBounds(model, lb); // Масштаб/центр под старую жилу (коллайдер и AimPoint не сдвигаются).
            // Материал кристаллов по цвету старой жилы (Cyan/Violet/Magenta/Amber), порода — EnvRockDark.
            string cn = legacyCoreMat != null ? legacyCoreMat.name.ToLowerInvariant() : ""; Color cc = legacyCoreMat != null && legacyCoreMat.HasProperty("_BaseColor") ? legacyCoreMat.GetColor("_BaseColor") : (legacyCoreMat != null && legacyCoreMat.HasProperty("_Color") ? legacyCoreMat.GetColor("_Color") : Color.cyan); // Имя/цвет.
            string cryName = cn.Contains("violet") ? "EnvCrystalViolet" : (cn.Contains("magenta") ? "EnvCrystalMagenta" : (cn.Contains("amber") ? "EnvCrystalAmber" : (cn.Contains("cyan") ? "EnvCrystalCyan" : (cc.b > cc.r * 1.25f && cc.g < 0.5f ? "EnvCrystalViolet" : (cc.r > cc.b * 1.4f && cc.g > 0.45f ? "EnvCrystalAmber" : (cc.r > cc.g * 1.4f ? "EnvCrystalMagenta" : "EnvCrystalCyan")))))); // Выбор материала.
            Material cryAsset = EnvMat(cryName) ?? EnvMat("EnvCrystalCyan"); Material rockAsset = EnvMat("EnvRockDark") ?? EnvMat("EnvRockMid"); // Ассеты.
            Dictionary<string, Material> map = new Dictionary<string, Material> { { "EnvCrystalCyan", cryAsset }, { "EnvCrystalViolet", cryAsset }, { "EnvCrystalMagenta", cryAsset }, { "EnvCrystalAmber", cryAsset }, { "EnvRockDark", rockAsset }, { "EnvRockMid", rockAsset } }; // Соответствие.
            RemapEnvMaterials(model, map); // Единый цвет кристаллов жилы (далее CrystalVein клонирует материал для затухания Emission).
            Transform newCore = FindDeepEnv(model, "Core"); Transform newRock = FindDeepEnv(model, "RockBase"); List<Transform> shards = new List<Transform>(); // Новые части.
            for (int i = 0; i < model.childCount; i++) { Transform c = model.GetChild(i); if (c != null && c.name.StartsWith("Shard_") && c.GetComponent<Renderer>() != null) shards.Add(c); } // Осколки Shard_0..3.
            shards.Sort((a, b) => string.CompareOrdinal(a.name, b.name)); // Детерминированный порядок откола.
            if (newCore == null || newCore.GetComponent<Renderer>() == null || newRock == null || shards.Count == 0) { Object.Destroy(model.gameObject); return false; } // Защита.
            // Скрываем старые примитивы (имена Mound/CrystalCore/Shard0... остаются в иерархии для совместимости).
            EnvModelLegacyHiddenCount += HideLegacyObject(core) + HideLegacyObject(rockBase); // Ядро и порода.
            if (segments != null) for (int i = 0; i < segments.Count; i++) EnvModelLegacyHiddenCount += HideLegacyObject(segments[i]); // Сегменты.
            if (segments != null) { segments.Clear(); segments.AddRange(shards); } // Новые сегменты для откола.
            core = newCore; rockBase = newRock; // Новые ядро и порода (порода остаётся после выработки).
            DecorTag tag = frame.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new string[0]; // Осколки жилы не скрываем как «детали» (они откалываются физически).
            if (frame.GetComponent<LODGroup>() != null) SetEnvironmentLod(frame, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "RockBase"), RendererDeep(model, "Core")); // LODGroup: обновляем существующий; у полей/кластеров его добавит вызывающий код или BuildWorldOptimizations.
            EnvModelCrystalCount++; RegisterEnvModel(model); return true; // Заменено.
        }

        // =====================================================================================
        // 3. Маячки RoadBeacon_* (шаг 3), IndustrialBeacon_* (биомы) и аварийные BeaconBody у Beacon_* (вехи)
        // =====================================================================================
        void CopyPulse(PulseGlow src, Transform newLamp)
        {
            if (newLamp == null) return; // Нет лампы.
            Renderer nr = newLamp.GetComponent<Renderer>(); if (nr == null) return; // Нет рендерера.
            PulseGlow p = newLamp.GetComponent<PulseGlow>(); if (p == null) p = newLamp.gameObject.AddComponent<PulseGlow>(); // Компонент мигания.
            p.Target = nr; // Новый рендерер.
            if (src != null) { p.Color = src.Color; p.MinIntensity = src.MinIntensity; p.MaxIntensity = src.MaxIntensity; p.Speed = src.Speed; p.Phase = src.Phase; } // Параметры старой лампы.
            else { p.Color = new Color(1f, 0.52f, 0.22f); p.MinIntensity = 0.12f; p.MaxIntensity = 0.85f; p.Speed = 1.5f; } // Запасные.
        }

        bool BindEnvDressBeacon(Transform root)
        {
            GameObject prefab = EnvPrefab("RoadBeacon"); if (prefab == null || root == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(root); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого маяка.
            Material baseM = MatDeep(root, "Base"), postM = MatDeep(root, "Post"), capM = MatDeep(root, "Cap"), headM = MatDeep(root, "Head"), hazM = MatDeep(root, "Hazard"), lampM = MatDeep(root, "Lamp"); // Старые общие материалы.
            Dictionary<string, Material> map = new Dictionary<string, Material> {
                { "EnvConcrete", baseM }, { "EnvPlasticBeige", baseM }, { "EnvMetalDark", postM }, { "EnvMetalRust", capM }, { "EnvMetalSteel", headM },
                { "EnvOrangeDark", capM }, { "EnvHazardYellow", hazM }, { "EnvLampAmber", lampM }, { "EnvLampCyan", lampM }, { "EnvLampRed", lampM },
                { "EnvRubber", postM }, { "EnvScreenDark", headM } }; // Все материалы — из общего набора шага 3 (инстансинг без роста числа материалов).
            EnvModelLegacyHiddenCount += HideDirectVisuals(root); // Скрываем Post/Base/Head/Cap/Hazard/Lamp; WarmBeaconLight остаётся.
            Transform model = SpawnEnvModel(prefab, root, "RoadBeaconModel"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб/материалы.
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "AntennaTip", "Panel" }; // Детали упрощённого LOD.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Body"), RendererDeep(model, "Lamp"), RendererDeep(model, "Tripod")); // LODGroup.
            EnvModelBeaconCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        bool BindEnvIndustrialBeacon(Transform root)
        {
            GameObject prefab = EnvPrefab("RoadBeacon"); if (prefab == null || root == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(root); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого маяка.
            Transform oldLamp = FindDeepEnv(root, "Lamp"); PulseGlow oldPulse = oldLamp != null ? oldLamp.GetComponent<PulseGlow>() : null; Material oldLampMat = MatDeep(root, "Lamp"); // Старая мигающая лампа.
            Material poleM = MatDeep(root, "Pole"), braceM = MatDeep(root, "Brace"); // Материалы руин.
            Dictionary<string, Material> map = new Dictionary<string, Material> { { "EnvMetalDark", poleM }, { "EnvMetalSteel", poleM }, { "EnvConcrete", poleM }, { "EnvScreenDark", poleM }, { "EnvMetalRust", braceM }, { "EnvPlasticBeige", braceM }, { "EnvLampAmber", oldLampMat }, { "EnvLampRed", oldLampMat } }; // Тёмный металл + цвет лампы; оранжевый корпус/жёлтый/экран — фирменные Env*-ассеты.
            EnvModelLegacyHiddenCount += HideDirectVisuals(root); // Скрываем Pole/Brace/Lamp; BeaconLight (если есть) остаётся.
            Transform model = SpawnEnvModel(prefab, root, "RoadBeaconModel"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб/материалы.
            CopyPulse(oldPulse, FindDeepEnv(model, "Lamp")); // Переносим мигание на новую лампу.
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "AntennaTip", "Panel" }; // Детали упрощённого LOD.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Body"), RendererDeep(model, "Lamp"), RendererDeep(model, "Tripod")); // LODGroup.
            EnvModelBeaconCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        bool BindEnvRoadsideBeacon(Transform root)
        {
            Transform oldBody = root != null ? root.Find("BeaconBody") : null; if (oldBody == null) return false; // Только аварийные маячки (не вешки-столбики).
            GameObject prefab = EnvPrefab("RoadBeacon"); if (prefab == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(oldBody); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого корпуса.
            Transform oldLamp = oldBody.Find("Lamp"); PulseGlow oldPulse = oldLamp != null ? oldLamp.GetComponent<PulseGlow>() : null; Material oldLampMat = oldLamp != null && oldLamp.GetComponent<Renderer>() != null ? oldLamp.GetComponent<Renderer>().sharedMaterial : null; // Старая лампа (мигание/цвет).
            Transform model = SpawnEnvModel(prefab, root, "BeaconBody"); if (model == null) return false; // Новая модель занимает имя BeaconBody (прямой ребёнок фрейма).
            FitModelToBounds(model, lb); // Масштаб под старый мини-маячок.
            RemapEnvMaterials(model, new Dictionary<string, Material> { { "EnvLampAmber", oldLampMat }, { "EnvLampRed", oldLampMat } }); // Лампа — цвет старой (янтарная/красная); корпус остаётся оранжевым Env*-ассетом.
            CopyPulse(oldPulse, model.Find("Lamp")); // PulseGlow на новой лампе (тест и визуал мигания).
            EnvModelLegacyHiddenCount += HideLegacyObject(oldBody); oldBody.name = "LegacyBeaconBody"; // Старый корпус скрыт и переименован (чтобы Find("BeaconBody") находил новый).
            DecorTag tag = root.GetComponent<DecorTag>(); if (tag != null) tag.DetailChildNames = new[] { "AntennaTip", "Panel" }; // Детали упрощённого LOD.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Body"), RendererDeep(model, "Lamp"), RendererDeep(model, "Tripod")); // LODGroup.
            EnvModelBeaconCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 4. Почтоматы Mailbox_i/Postbox → PostTerminal (лицом в -X, как старый Postbox)
        // =====================================================================================
        bool BindEnvPostTerminal(Transform root)
        {
            Transform postbox = root != null ? root.Find("Postbox") : null; if (postbox == null) return false; // Корень почтомата.
            GameObject prefab = EnvPrefab("PostTerminal"); if (prefab == null) return false; // Нет префаба.
            Renderer[] legacy = ActiveVisualRenderers(postbox); Bounds lb; if (!TryVisualBounds(legacy, out lb)) return false; // Габариты старого почтомата.
            Material bodyM = MatDeep(postbox, "Body"), plateM = MatDeep(postbox, "Pedestal"), darkM = MatDeep(postbox, "Base"), dispM = MatDeep(postbox, "Display"), whiteM = MatDeep(postbox, "Stamp"), tipM = MatDeep(postbox, "AntennaTip"); // Старые материалы.
            Dictionary<string, Material> map = new Dictionary<string, Material> {
                { "EnvOrangeEnamel", bodyM }, { "EnvOrangeDark", bodyM }, { "EnvPlasticBeige", whiteM ?? plateM }, { "EnvConcrete", whiteM ?? plateM }, { "EnvHazardYellow", whiteM ?? plateM },
                { "EnvMetalDark", darkM }, { "EnvRubber", darkM }, { "EnvScreenDark", darkM }, { "EnvMetalSteel", plateM }, { "EnvMetalRust", plateM },
                { "EnvLampCyan", dispM }, { "EnvLampAmber", tipM ?? dispM }, { "EnvLampRed", dispM } }; // Сохраняем янтарный корпус/бирюзовый экран и общий набор материалов.
            EnvModelLegacyHiddenCount += HideDirectVisuals(postbox); // Скрываем Base/Pedestal/Body/.../Bolt*; MailboxMarker (под фреймом) не тронут.
            Transform model = SpawnEnvModel(prefab, postbox, "PostTerminalModel"); if (model == null) return false; // Новая модель.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб/материалы.
            EnvModelTerminalCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 5. Ящики бокового лута: SideDebris_*/Crate (шаг 3) и визуалы боковых ресурсов Pickup_* (SideLoot != crystal) → LootCrate
        // =====================================================================================
        bool BindEnvDebrisCrate(Transform root)
        {
            Transform crate = root != null ? root.Find("Crate") : null; if (crate == null) return false; // Старый бетонный блок-ящик в обломках.
            GameObject prefab = ResPrefab("LootCrate"); if (prefab == null) return false; // v0.69: новый скруглённый экспедиционный кофр из Resources/LootCrate.fbx.
            Renderer cr = crate.GetComponent<Renderer>(); if (cr == null) return false; Bounds lb = cr.bounds; if (lb.size.y < 0.01f) return false; // Габариты блока.
            float yaw = crate.localEulerAngles.y; // Поворот блока вокруг Y.
            Material plateM = MatDeep(root, "Plate"), crateM = MatDeep(root, "Crate"), tankM = MatDeep(root, "Tank"), pipeM = MatDeep(root, "PipeBit"), hazM = MatDeep(root, "Hazard"); // Старые общие материалы шага 3.
            Dictionary<string, Material> map = new Dictionary<string, Material> {
                { "EnvOrangeEnamel", plateM ?? crateM }, { "EnvPlasticBeige", crateM }, { "EnvConcrete", crateM }, { "EnvMetalDark", tankM ?? crateM }, { "EnvMetalRust", tankM ?? crateM },
                { "EnvMetalSteel", pipeM ?? tankM }, { "EnvHazardYellow", hazM ?? plateM }, { "EnvLampAmber", _dLampAmber }, { "EnvLampCyan", _dLampAmber }, { "EnvLampRed", _dLampAmber },
                { "EnvScreenDark", tankM ?? crateM }, { "EnvRubber", tankM ?? crateM } }; // Только общие материалы шага 3.
            EnvModelLegacyHiddenCount += HideLegacyObject(crate); // Скрываем старый блок (имя Crate остаётся).
            Transform model = SpawnEnvModel(prefab, root, "LootCrateModel"); if (model == null) return false; // Новая модель.
            model.localRotation = Quaternion.Euler(0f, yaw, 0f); // Поворот блока.
            FitModelToBounds(model, lb); RemapEnvMaterials(model, map); // Масштаб/материалы.
            SetEnvironmentLod(root, lb.size.y, ActiveVisualRenderers(model), RendererDeep(model, "Body"), RendererDeep(model, "Lid"), RendererDeep(model, "Trim")); // LODGroup.
            EnvModelCrateCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        bool BindEnvSideLootCrate(WorldPickup pickup)
        {
            if (pickup == null || pickup.Go == null || !pickup.SideLoot || pickup.Id == "crystal") return false; // Только боковые ресурсы (кристаллы остаются друзами).
            Transform vis = pickup.Go.transform; GameObject prefab = ResPrefab("LootCrate"); if (prefab == null) return false; // v0.69: новый скруглённый экспедиционный кофр.
            Renderer[] legacy = ActiveVisualRenderers(vis); Bounds lb; bool hasBounds = TryVisualBounds(legacy, out lb); // Габариты старого визуала ресурса (у полимеров старого меша нет — ставим ящик по умолчанию).
            if (!hasBounds) { lb = new Bounds(vis.position + Vector3.up * 0.34f, new Vector3(0.62f, 0.62f, 0.62f)); } // Базовые габариты.
            float th = Mathf.Clamp(lb.size.y * 1.25f, 0.50f, 0.80f); Bounds target = lb; target.size = new Vector3(lb.size.x, th, lb.size.z); target.center = new Vector3(lb.center.x, lb.min.y + th * 0.5f, lb.center.z); // Контейнер по размеру ресурса, на той же высоте.
            EnvModelLegacyHiddenCount += HideDirectVisuals(vis); // Скрываем старые примитивы ресурса (имена PlateA/Ice0/... остаются).
            Transform model = SpawnEnvModel(prefab, vis, "LootCrateModel"); if (model == null) return false; // Новая модель (материалы Res* с GPU Instancing).
            FitModelToBounds(model, target); // Масштаб/позиция.
            pickup.VisualModelBound = true; EnsurePickupCollider(pickup); // v0.77: точный триггер подбора по габаритам нового визуала.
            EnvModelCrateCount++; RegisterEnvModel(model); return true; // Учтено.
        }

        // =====================================================================================
        // 5b. v0.69: детализированные модели ресурсов вдоль дороги/у POI (Blender FBX → Resources/Prototype/Resources).
        //     Подменяется только визуал контейнера Visual: старые примитивы скрываются, маркер/запись/позиция/подбор не меняются.
        // =====================================================================================
        bool BindResourcePickupVisual(WorldPickup pickup)
        {
            if (pickup == null || pickup.Go == null) return false;
            if (pickup.VisualModelBound) return true; // Уже подключена детализированная модель.
            string modelName = ResourceModelForId(pickup.Id);
            if (string.IsNullOrEmpty(modelName)) return false;
            GameObject prefab = ResPrefab(modelName); if (prefab == null) return false;
            Transform vis = pickup.Go.transform;
            Renderer[] legacy = ActiveVisualRenderers(vis); Bounds lb; bool hasBounds = TryVisualBounds(legacy, out lb);
            EnvModelLegacyHiddenCount += HideDirectVisuals(vis); // Старые кубы/сферы/пирамидки скрыты (имена/рендереры для совместимости остаются).
            Transform model = SpawnEnvModel(prefab, vis, modelName + "Model"); if (model == null) return false;
            // Ground-based модели ставим основанием на грунт (Visual поднят на +0.18 м относительно фрейма), ручные приборы — по центру.
            bool grounded = modelName == "CrystalShard" || modelName == "TechScrap" || modelName == "IceChunk" || modelName == "PlankBundle" || modelName == "PolymerRoll";
            float scale = modelName == "TechScrap" ? 0.88f : (modelName == "PlankBundle" ? 0.92f : (modelName == "PolymerRoll" ? 0.94f : 1.0f));
            if (modelName == "EnergyCell" || modelName == "AirFilter") scale = 0.85f;
            if (modelName == "Cassette") scale = 0.95f;
            model.localScale = Vector3.one * scale;
            model.localPosition = new Vector3(0f, grounded ? -0.18f : -0.02f, 0f);
            // Детерминированный разворот для разнообразия вдоль трассы.
            float yaw = ((pickup.Index * 47) % 360 + 360) % 360;
            model.localRotation = Quaternion.Euler(0f, yaw, 0f);
            pickup.VisualModelBound = true; EnsurePickupCollider(pickup); // v0.77: точный триггер подбора по габаритам новой модели.
            ResourceModelBoundCount++; RegisterEnvModel(model);
            return true;
        }

        // v0.69: обломки упавшего зонда в POI (SidePoi_*_ProbeWreck) → детализированная модель ProbeWreck с антеннами/панелями.
        // Сохраняет коллайдер, свет, маркер и лут-точки; Lamp получает PulseGlow.
        bool TrySpawnProbeWreckModel(Transform frame, Material lampMat)
        {
            if (frame == null) return false;
            GameObject prefab = ResPrefab("ProbeWreck"); if (prefab == null) return false;
            EnvModelLegacyHiddenCount += HideDirectVisuals(frame); // Старые примитивы Hull/Wing/Dish/Mast/Lamp скрыты.
            Transform model = SpawnEnvModel(prefab, frame, "ProbeWreckModel"); if (model == null) return false;
            Transform lampT = FindDeepEnv(model, "Lamp");
            if (lampT != null)
            {
                Renderer lr = lampT.GetComponent<Renderer>();
                if (lr != null)
                {
                    if (lampMat != null) lr.sharedMaterial = lampMat;
                    PulseGlow pulse = lampT.GetComponent<PulseGlow>(); if (pulse == null) pulse = lampT.gameObject.AddComponent<PulseGlow>();
                    pulse.Target = lr; pulse.Color = new Color(1f, 0.5f, 0.22f); pulse.MinIntensity = 0.12f; pulse.MaxIntensity = 0.85f; pulse.Speed = 1.4f;
                }
            }
            ResourceModelBoundCount++; RegisterEnvModel(model);
            return true;
        }

        // =====================================================================================
        // 6. Проход по миру после BuildWorldDressing (до BuildWorldOptimizations): подменяет визуал на моделях окружения
        // =====================================================================================
        void BuildEnvironmentModels()
        {
            if (_worldRoot == null) return; // Мир не готов.
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); // Замер.
            List<Transform> children = new List<Transform>(); for (int i = 0; i < _worldRoot.childCount; i++) children.Add(_worldRoot.GetChild(i)); // Снимок прямых детей.
            for (int i = 0; i < children.Count; i++)
            {
                Transform ch = children[i]; if (ch == null) continue; string nm = ch.name; // Имя объекта.
                if (nm.StartsWith("Flora_Tree_")) { BindEnvTree(ch, (_envTreeCounter++ % 2 == 0) ? "AlienTree_01" : "AlienTree_02"); } // Деревья шага 3.
                else if (nm.StartsWith("ForestTree_")) { BindEnvTree(ch, (_envTreeCounter++ % 2 == 0) ? "AlienTree_01" : "AlienTree_02"); } // Кристальный лес.
                else if (nm.StartsWith("Landmark_GiantTree_")) { BindEnvTree(ch, "AlienTree_02"); } // Гигантское дерево-лендмарк.
                else if (nm.StartsWith("Flora_Bush_")) { BindEnvBush(ch); } // v0.64: споровые кусты — отдельная модель AlienBush_01.
                else if (nm.StartsWith("DressCrystal_")) { BindEnvDressCrystal(ch); } // Декоративные друзы.
                else if (nm.StartsWith("RoadBeacon_")) { BindEnvDressBeacon(ch); } // Индустриальные маячки шага 3.
                else if (nm.StartsWith("IndustrialBeacon_")) { BindEnvIndustrialBeacon(ch); } // Маяки индустриального каньона.
                else if (nm.StartsWith("Beacon_")) { BindEnvRoadsideBeacon(ch); } // Аварийные маячки вдоль колеи.
                else if (nm.StartsWith("SideDebris_")) { BindEnvDebrisCrate(ch); } // Ящик в обломках у боковых зон.
                else if (nm.StartsWith("Mailbox_")) { BindEnvPostTerminal(ch); } // Почтоматы на чекпоинтах.
            }
            // v0.69: все придорожные ресурсы и боковые кристаллы получают детализированные модели; боковой лут (кроме кристаллов) — новые кофры LootCrate.
            for (int i = 0; i < _pickups.Count; i++) { WorldPickup p = _pickups[i]; if (p == null) continue; if (p.SideLoot && p.Id != "crystal") BindEnvSideLootCrate(p); else BindResourcePickupVisual(p); }
            Debug.Log($"[LunarVan] Environment models (v0.69): bound={EnvModelBoundCount} (trees={EnvModelTreeCount}, bushes={EnvModelBushCount}, crystals={EnvModelCrystalCount}, beacons={EnvModelBeaconCount}, terminals={EnvModelTerminalCount}, crates={EnvModelCrateCount}), resources={ResourceModelBoundCount}, legacyHidden={EnvModelLegacyHiddenCount}, renderers={EnvModelRendererCount}, time={sw.ElapsedMilliseconds} ms"); // Лог.
        }
    }
}
