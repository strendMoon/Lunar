using System.Collections.Generic; // HashSet, List.
using UnityEngine; // GameObject, Transform, Material, Renderer, LODGroup, OcclusionArea.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Шаг 4 (v0.31-dev): оптимизация рендера и физики под слабые ПК.
    /// Проход выполняется один раз после генерации мира и не меняет геймплей:
    /// 1) GPU Instancing включается на всех материалах геометрии сгенерированного мира (повторяющиеся объекты рисуются инстансами);
    /// 2) LODGroup получают все декоративные объекты и крупные статичные конструкции с несколькими рендерерами (полный LOD → упрощённый → отсечение);
    /// 3) неподвижные объекты помечаются Static (динамика — части жил, парящие камни, предметы, почтоматы, буровые — остаётся нестатичной);
    /// 4) Occlusion Area покрывает всю карту (для Occlusion Culling; рантайм-окклюзия декора идёт через WorldQualityManager);
    /// 5) тяжёлые MeshCollider заменяются примитивными Box/Sphere/Capsule (коллайдеры не удаляются).
    /// Менеджер качества (WorldQualityManager) при смене пресетов меняет только визуал/рендереры — коллайдеры, статика и физика неизменны.
    /// </summary>
    public partial class WorldBootstrap
    {
        // Публичная статистика шага 4 (для тестов/лога).
        public int OptMaterialCount { get; private set; } // Уникальных материалов геометрии в мире.
        public int OptInstancedMaterialCount { get; private set; } // Из них с включённым GPU Instancing.
        public int OptInstancingEnabled { get; private set; } // Сколько материалов пришлось включить в проходе.
        public int OptAddedLodGroups { get; private set; } // Сколько LODGroup добавлено проходом.
        public int OptLodGroupCount { get; private set; } // Всего LODGroup в мире после прохода.
        public int OptStaticTransformCount { get; private set; } // Статичных трансформов в мире.
        public int OptMeshCollidersReplaced { get; private set; } // MeshCollider, заменённых примитивами.
        public int OptOcclusionAreas { get; private set; } // Occlusion Area (покрывает всю карту).
        // v1.11: отложенное назначение слоёв дистанционного отсечения (после кадра сборки мира, когда временные коллайдеры примитивов уже уничтожены).
        struct PendingRenderLayer { public GameObject Go; public int Layer; }
        readonly List<PendingRenderLayer> _pendingRenderLayers = new List<PendingRenderLayer>(); // Очередь «рендерер → слой».
        int _pendingLayerFrame; // Кадр, с которого можно применять (следующий после сборки мира).
        public int PendingRenderLayerCount => _pendingRenderLayers.Count; // Для тестов/отладки.
        public int AppliedRenderLayersCount { get; private set; } // Сколько рендереров получило слой отсечения.
        public int SkippedColliderRenderLayers { get; private set; } // Сколько рендереров оставлено на физическом слое (у них постоянный коллайдер).

        // Ставит рендерер в очередь на перенос на слой отсечения (SmallDetails/LargeLandmarks); рендереры с постоянными коллайдерами останутся на Prop/Step.
        public void EnqueueRenderLayer(GameObject go, int layer) { if (go == null) return; _pendingRenderLayers.Add(new PendingRenderLayer { Go = go, Layer = layer }); _pendingLayerFrame = Time.frameCount + 1; }

        // Применяет очередь слоёв (вызывается из LateUpdate на следующем кадре после сборки мира).
        void ApplyPendingRenderLayers()
        {
            int applied = 0, skipped = 0; // Счётчики.
            for (int i = 0; i < _pendingRenderLayers.Count; i++) // По очереди.
            {
                PendingRenderLayer pl = _pendingRenderLayers[i]; GameObject go = pl.Go; if (go == null) continue; // Объект уничтожен.
                if (go.GetComponent<Collider>() != null) { skipped++; continue; } // Постоянный коллайдер (ствол/валун/перила/настил) — остаётся на Prop/Step, физика не меняется.
                if (go.layer != pl.Layer) go.layer = pl.Layer; applied++; // Слой дистанционного отсечения.
            }
            _pendingRenderLayers.Clear(); AppliedRenderLayersCount += applied; SkippedColliderRenderLayers += skipped; // Итог.
        }

        // Проход оптимизации: вызывается в конце BuildExpedition после всей расстановки объектов (до регистрации в WorldQualityManager).
        void BuildWorldOptimizations()
        {
            if (_worldRoot == null) return; // Мир не готов.
            // --- 1. GPU Instancing на всех материалах геометрии мира (деревья, камни, кристаллы, детали окружения, постройки) ---
            HashSet<Material> materials = new HashSet<Material>(); // Уникальные материалы.
            int toggled = 0; // Сколько включили.
            Renderer[] renderers = _worldRoot.GetComponentsInChildren<Renderer>(true); // Все рендереры мира.
            for (int i = 0; i < renderers.Length; i++) // По рендерерам.
            {
                Renderer r = renderers[i]; if (r == null || r is Terrain || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; // Только геометрия (рельеф, частицы и линии не инстансируются).
                Material[] mats = r.sharedMaterials; if (mats == null) continue; // Материалы.
                for (int k = 0; k < mats.Length; k++) // По материалам.
                {
                    Material m = mats[k]; if (m == null) continue; // Пропуск.
                    if (!m.enableInstancing) { m.enableInstancing = true; toggled++; } // Включаем GPU Instancing.
                    materials.Add(m); // Учитываем уникальный материал.
                }
            }
            int instanced = 0; foreach (Material m in materials) if (m != null && m.enableInstancing) instanced++; // Считаем инстансируемые.
            OptMaterialCount = materials.Count; OptInstancedMaterialCount = instanced; OptInstancingEnabled = toggled; // Статистика.

            // --- 2. LODGroup для всего декора и крупных статичных конструкций (если ещё нет) ---
            int added = 0; // Счётчик добавленных.
            Transform[] allTransforms = _worldRoot.GetComponentsInChildren<Transform>(true); // Все объекты мира.
            for (int i = 0; i < allTransforms.Length; i++) // По объектам.
            {
                Transform t = allTransforms[i]; if (t == null || t.GetComponent<LODGroup>() != null) continue; // Уже есть LODGroup.
                if (t.GetComponentInChildren<LODGroup>(true) != null) continue; // Внутри уже есть LODGroup — не создаём вложенный.
                int meshCount = 0; MeshRenderer[] mrs = t.GetComponentsInChildren<MeshRenderer>(true); // Геометрия поддерева.
                for (int k = 0; k < mrs.Length; k++) if (mrs[k] != null) meshCount++; // Считаем.
                if (meshCount < 2) continue; // Одиночный рендерер не нуждается в LODGroup.
                bool isDecor = t.GetComponent<DecorTag>() != null; // Декоративный объект (камень, дерево, кристалл, куст, эстакада, вышка, гейзер и т.д.).
                bool isRootConstruction = t.parent == _worldRoot && IsImmovableForOptimization(t) && !t.name.StartsWith("Pickup"); // Крупные корневые конструкции (чекпоинты, терминал, стартовые объекты).
                if (!isDecor && !isRootConstruction) continue; // Только декор и крупные статичные конструкции.
                Bounds b = mrs[0].bounds; for (int k = 1; k < mrs.Length; k++) if (mrs[k] != null) b.Encapsulate(mrs[k].bounds); // Общие габариты.
                AddLodGroup(t, Mathf.Max(1f, b.size.y)); // Полный LOD → упрощённый → отсечение на дальней дистанции.
                added++; // Учтено.
            }
            OptAddedLodGroups = added; OptLodGroupCount = _worldRoot.GetComponentsInChildren<LODGroup>(true).Length; // Статистика.

            // --- 3. Static для неподвижных объектов (динамика остаётся нестатичной) ---
            int staticCount = 0; // Счётчик статичных трансформов.
            for (int i = 0; i < allTransforms.Length; i++) // По объектам.
            {
                Transform t = allTransforms[i]; if (t == null || t == _worldRoot) continue; // Корень-контейнер не трогаем.
                if (IsImmovableForOptimization(t)) { if (!t.gameObject.isStatic) t.gameObject.isStatic = true; } // Помечаем неподвижный.
                else if (t.gameObject.isStatic) t.gameObject.isStatic = false; // Динамический объект не должен быть Static.
                if (t.gameObject.isStatic) staticCount++; // Считаем.
            }
            OptStaticTransformCount = staticCount; // Статистика.

            // --- 4. Occlusion Culling: Occlusion Area на всю карту (камеры включают useOcclusionCulling; декор дополнительно отсекается рантайм-окклюзией) ---
            Transform oaT = _worldRoot.Find("WorldOcclusionArea"); if (oaT == null) oaT = RuntimeKit.Child("WorldOcclusionArea", _worldRoot, Vector3.zero); // Объект области.
            oaT.gameObject.isStatic = true; // Статичная область.
            OcclusionArea area = oaT.GetComponent<OcclusionArea>(); if (area == null) area = oaT.gameObject.AddComponent<OcclusionArea>(); // Компонент Occlusion Area.
            area.center = new Vector3(PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX * 0.5f, PlanetTerrain.TerrainBaseY + PlanetTerrain.TerrainHeightRange * 0.5f, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ * 0.5f); // Центр карты.
            area.size = new Vector3(PlanetTerrain.TerrainSizeX, PlanetTerrain.TerrainHeightRange, PlanetTerrain.TerrainSizeZ); // Вся карта 2000×8000 м по высоте рельефа.
            OptOcclusionAreas = _worldRoot.GetComponentsInChildren<OcclusionArea>(true).Length; // Статистика.

            // --- 5. Только простые примитивные коллайдеры: тяжёлые MeshCollider заменяются Box/Sphere/Capsule (физика сохраняется) ---
            OptMeshCollidersReplaced = RuntimeKit.ReplaceMeshCollidersWithPrimitives(_worldRoot.gameObject); // Замена по габаритам мешей.

            Debug.Log($"[LunarVan] Map optimizations (step 4): materials={OptMaterialCount}, instanced={OptInstancedMaterialCount} (enabled={OptInstancingEnabled}), lodGroups={OptLodGroupCount} (+{OptAddedLodGroups}), staticTransforms={OptStaticTransformCount}, occlusionAreas={OptOcclusionAreas}, meshCollidersReplaced={OptMeshCollidersReplaced}"); // Лог.
        }

        // Можно ли считать объект неподвижным (Static): исключаем динамику — части жил, парящие камни, предметы, почтоматы, буровые, физику.
        bool IsImmovableForOptimization(Transform t)
        {
            if (t == null) return false; // Нет объекта.
            if (t.GetComponentInParent<FloatBob>() != null) return false; // Парящий камень (BobRoot и его потомки двигаются).
            if (t.GetComponentInParent<ParticleSystem>() != null) return false; // Пар гейзеров / частицы.
            CrystalVein vein = t.GetComponentInParent<CrystalVein>(); // Жила.
            if (vein != null && t != vein.transform) return false; // Кристаллы/осколки жилы динамические (тряска, откол, масштаб).
            if (t.GetComponentInParent<Rigidbody>() != null) return false; // Физические объекты (осколки, предметы).
            if (HasAncestorPrefix(t, "Pickup_")) return false; // Подбираемые ресурсы (WorldPickup — не компонент, а запись с корнем Pickup_*).
            if (HasAncestorPrefix(t, "Mailbox_")) return false; // Почтомат (маркер/письма — интерактивный объект).
            if (t.GetComponentInParent<CrystalDrill>() != null) return false; // Установленная буровая (динамическая).
            return true; // Неподвижный объект.
        }

        // Есть ли у объекта или его предков имя с указанным префиксом (для групп Pickup_/Mailbox_).
        bool HasAncestorPrefix(Transform t, string prefix)
        {
            for (Transform c = t; c != null && c != _worldRoot; c = c.parent) if (c.name.StartsWith(prefix)) return true; // Нашли группу.
            return false; // Нет.
        }
    }
}
