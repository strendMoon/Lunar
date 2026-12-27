using System; // Type, Enum.
using System.Collections.Generic; // List.
using System.Reflection; // Reflection (URP renderer features / SSAO).
using UnityEngine; // Unity API.
using UnityEngine.Rendering; // GraphicsSettings, ReflectionProbe.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v0.59: визуальный пакет графики (только рендер, без логики/коллайдеров/UI/сети):
    ///  • Reflection Probes внутри салона броневика, снаружи (у броневика) и на стартовой площадке (Realtime, ViaScripting, периодический рендер);
    ///  • объёмные конусы света фар (VolumetricBeam) и мягкое рассеивание солнца (VolumetricSunGlow) — объёмный атмосферный туман;
    ///  • привязка SSAO (Screen Space Ambient Occlusion) и Reflection Probes к пресетам качества (High/Ultra — полные, Medium — упрощённые, Low — выкл).
    /// </summary>
    public class GraphicsPolish : MonoBehaviour
    {
        public static GraphicsPolish Instance { get; private set; } // Текущий экземпляр (для тестов/отладки).
        // --- Публичное состояние качества (для тестов/меню настроек) ---
        public static bool SsaoActiveNow { get; private set; } // Активен ли SSAO на текущем пресете.
        public static float SsaoIntensityNow { get; private set; } // Текущая интенсивность SSAO.
        public static float SsaoRadiusNow { get; private set; } // Текущий радиус SSAO.
        public static int UrpMainShadowResolutionNow { get; private set; } // Разрешение карты теней основного света (2048 High / 4096 Ultra).
        public static int ProbeResolutionNow { get; private set; } // Разрешение Reflection Probes на текущем пресете.

        public int BeamCount => _beams.Count; // Сколько конусов света фар создано.
        public float BeamIntensityNow { get; private set; } // Текущая яркость объёмных лучей фар.
        public float SunGlowIntensityNow { get; private set; } // Текущая яркость рассеивания солнца.
        public int ProbeCount => _probes.Count; // Сколько Reflection Probes найдено.
        public bool ProbesEnabledNow { get; private set; } // Включены ли Reflection Probes на текущем пресете.
        public int ProbeRenderCount { get; private set; } // Сколько раз пробы обновлялись через RenderProbe.
        public static bool InteriorProbeEnabledNow { get; private set; } // v1.11: Realtime Reflection Probe в салоне включена (Высокие/Ультра; на Ультра — 256).

        WorldBootstrap _world; // Мир.
        readonly List<Renderer> _beams = new List<Renderer>(); // Конусы света фар (вне иерархии броневика, чтобы не раздувать его габариты/коллайдеры).
        readonly List<Light> _beamLights = new List<Light>(); // Фары, за которыми следуют конусы.
        readonly List<float> _beamRanges = new List<float>(); // Длина каждого конуса.
        readonly List<ReflectionProbe> _probes = new List<ReflectionProbe>(); // Пробы отражений.
        Material _glowMat; // Материал ореола солнца (объёмные лучи фар v0.65 отключены).
        Renderer _sunGlow; // Квад рассеивания солнца.
        float _probeTimer = 1.6f; int _lastTier = -1; int _probeCursor; // Таймер/курсор обновления проб (по одной пробе за тик — без пиков кадра) и последний пресет.

        // --- Создание Reflection Probe (Realtime, ViaScripting; рендер по таймеру из GraphicsPolish.Update) ---
        public static ReflectionProbe CreateProbe(Transform parent, string name, Vector3 localPos, Vector3 size, bool boxProjection, bool interior, float intensity, float blend = 0.35f)
        {
            Transform t = RuntimeKit.Child(name, parent, localPos); // Дочерний объект (локальная позиция).
            GameObject go = t.gameObject; ReflectionProbe p = go.AddComponent<ReflectionProbe>(); // Компонент пробы.
            p.mode = ReflectionProbeMode.Realtime; // Реальное время (обновляется периодически, не каждый кадр).
            p.refreshMode = ReflectionProbeRefreshMode.ViaScripting; // Рендерим вызовом RenderProbe() по таймеру (контроль стоимости).
            p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces; // По граням, чтобы не давать пиков кадра.
            p.size = size; p.center = Vector3.zero; p.boxProjection = boxProjection; // Объём (Box Projection для салона — точные отражения на стенах/приборке).
            p.blendDistance = boxProjection ? blend : 0f; p.importance = interior ? 2 : 1; p.intensity = intensity; // Важность/яркость.
            p.resolution = 128; p.hdr = true; p.nearClipPlane = interior ? 0.06f : 0.15f; p.farClipPlane = interior ? 90f : 220f; // Параметры.
            p.clearFlags = interior ? ReflectionProbeClearFlags.SolidColor : ReflectionProbeClearFlags.Skybox; // В салоне тёмный фон, снаружи небо.
            p.backgroundColor = interior ? new Color(0.035f, 0.045f, 0.065f, 1f) : Color.black; // Фон салона.
            p.shadowDistance = interior ? 25f : 80f; // Ближние тени в отражениях.
            p.cullingMask = 0x7FFFFFFF & ~(1 << Layers.Preview); // Всё, кроме служебной сцены превью.
            p.enabled = true; // Активна (детально включается/выключается по качеству).
            return p; // Готовая проба.
        }

        // Вызывается из WorldBootstrap.Start после BuildExpedition/Quality.Initialize.
        public void Initialize(WorldBootstrap world)
        {
            _world = world; Instance = this; // Ссылки.
            BuildVolumetricBeams(); // Объёмные конусы фар.
            BuildSunGlow(); // Рассеивание солнца в атмосфере.
            RefreshProbeList(); // Находим все пробы (салон/экстерьер/площадка).
            ApplyUrpQuality(EnvironmentQuality.Tier); // SSAO/тени/пробы по текущему пресету.
            _lastTier = EnvironmentQuality.Tier; _probeTimer = 1.6f; _probeCursor = 0; // Таймеры (первая проба рендерится через 1.6 с после старта).
            GameSettings.OnQualityChanged += OnQualityChanged; // Реакция на смену качества в меню.
        }

        void OnDestroy() { GameSettings.OnQualityChanged -= OnQualityChanged; if (Instance == this) Instance = null; } // Отписка.

        void OnQualityChanged(int tier) { ApplyUrpQuality(tier); _probeTimer = Mathf.Min(_probeTimer, 0.8f); } // Качество изменилось.

        // --- Статическая настройка URP: SSAO (ScreenSpaceAmbientOcclusion) и карта теней основного света через рефлексию ---
        public static void ApplyUrpQuality(int tier)
        {
            tier = Mathf.Clamp(tier, 0, 3); // 0 Низкое … 3 Ультра.
            bool ssao = tier >= 1; // SSAO: на Среднем упрощённый, на Высоком/Ультра полный, на Низком выкл.
            SsaoActiveNow = ssao; SsaoIntensityNow = tier >= 3 ? 1.0f : (tier == 2 ? 0.85f : (tier == 1 ? 0.45f : 0f)); SsaoRadiusNow = tier >= 3 ? 0.55f : (tier == 2 ? 0.50f : (tier == 1 ? 0.35f : 0f)); // Публичное состояние.
            UrpMainShadowResolutionNow = tier >= 3 ? 4096 : (tier == 2 ? 2048 : (tier == 1 ? 1024 : 512)); // 2048 High / 4096 Ultra.
            ProbeResolutionNow = tier >= 3 ? 256 : (tier == 2 ? 128 : (tier == 1 ? 64 : 64)); // Разрешение Reflection Probes по пресету.
            try // Всё через рефлексию: URP-типы не входят в asmdef рантайма.
            {
                RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline; if (rp == null) return; // Нет URP.
                Type rpType = rp.GetType(); // UniversalRenderPipelineAsset.
                // Ищем данные рендерера (m_RendererDataList / scriptableRendererData).
                object rendererData = null; // UniversalRendererData.
                FieldInfo rdl = rpType.GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); // Массив рендереров.
                if (rdl != null) { Array arr = rdl.GetValue(rp) as Array; if (arr != null && arr.Length > 0) rendererData = arr.GetValue(0); } // Первый рендерер (PC_Renderer).
                if (rendererData == null) { PropertyInfo prd = rpType.GetProperty("scriptableRendererData", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); if (prd != null) rendererData = prd.GetValue(rp); } // Запасной путь.
                if (rendererData != null) // Нашли рендерер.
                {
                    System.Collections.IEnumerable features = null; // Список Renderer Features.
                    FieldInfo ff = rendererData.GetType().GetField("m_RendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); // Поле списка.
                    if (ff != null) features = ff.GetValue(rendererData) as System.Collections.IEnumerable; // Список.
                    if (features == null) { PropertyInfo pf = rendererData.GetType().GetProperty("rendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); if (pf != null) features = pf.GetValue(rendererData) as System.Collections.IEnumerable; } // Свойство.
                    if (features != null) foreach (object feature in features) // По фичам рендерера.
                    {
                        if (feature == null) continue; // Пусто.
                        string tn = feature.GetType().Name; if (tn != "ScreenSpaceAmbientOcclusion") continue; // Нам нужен только SSAO.
                        try { MethodInfo setAct = feature.GetType().GetMethod("SetActive", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (setAct != null) setAct.Invoke(feature, new object[] { ssao }); else { FieldInfo act = feature.GetType().GetField("m_Active", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); if (act != null) act.SetValue(feature, ssao); } } catch { } // Вкл/выкл фичу.
                        FieldInfo sf = feature.GetType().GetField("m_Settings", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); if (sf == null) continue; // Настройки SSAO (struct).
                        object settings = sf.GetValue(feature); if (settings == null) continue; // Текущие настройки.
                        Type st = settings.GetType(); // Тип ScreenSpaceAmbientOcclusionSettings.
                        SetStructField(st, settings, "Intensity", SsaoIntensityNow); // Интенсивность.
                        SetStructField(st, settings, "Radius", SsaoRadiusNow); // Радиус.
                        SetStructField(st, settings, "DirectLightingStrength", tier >= 2 ? 0.32f : 0.15f); // Вклад прямого света.
                        SetStructField(st, settings, "Downsample", tier <= 1); // Упрощение на Среднем/Низком.
                        SetStructField(st, settings, "AfterOpaque", false); // После непрозрачных (качественнее).
                        SetStructField(st, settings, "Samples", tier >= 2 ? 2 : 1); // Качество сэмплов.
                        SetStructField(st, settings, "BlurQuality", tier >= 2 ? 1 : 0); // Размытие.
                        SetStructField(st, settings, "Falloff", 100f); SetStructField(st, settings, "SampleCount", -1); // Затухание/сэмплы.
                        SetStructField(st, settings, "AOMethod", 0); SetStructField(st, settings, "Source", 1); SetStructField(st, settings, "NormalSamples", 1); // Метод/источник.
                        sf.SetValue(feature, settings); // Записываем структуру обратно.
                    }
                }
            }
            catch (Exception) { /* Рефлексия не должна ломать игру — SSAO остаётся в состоянии из ассета. */ }
        }

        // Устанавливает поле структуры настроек SSAO (с приведением к типу поля: bool/int/float/enum).
        static void SetStructField(Type t, object boxed, string name, object value)
        {
            try
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (f == null) return; // Поля нет — пропускаем.
                object v = value; if (f.FieldType.IsEnum) v = Enum.ToObject(f.FieldType, Convert.ToInt32(value)); else if (f.FieldType == typeof(float)) v = Convert.ToSingle(value); else if (f.FieldType == typeof(int)) v = Convert.ToInt32(value); else if (f.FieldType == typeof(bool)) v = Convert.ToBoolean(value); // Приведение.
                f.SetValue(boxed, v); // Пишем.
            }
            catch (Exception) { } // Игнорируем несовпадения версий URP.
        }

        // Собирает все ReflectionProbe в сцене (салон/экстерьер/стартовая площадка) и применяет к ним текущее качество.
        void RefreshProbeList()
        {
            _probes.Clear(); ReflectionProbe[] all = FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include); // Все пробы.
            for (int i = 0; i < all.Length; i++) if (all[i] != null) _probes.Add(all[i]); // Список.
            ConfigureProbes(EnvironmentQuality.Tier); // Настройки по качеству.
        }

        // Настраивает пробы под пресет: High/Ultra — полные Realtime (128/256), Medium — упрощённые (64), Low — выключены.
        // v1.11: Низкие — пробы выключены; Средние — внешние (64); Высокие — все, включая салон (128); Ультра — все, салон Realtime (256).
        void ConfigureProbes(int tier)
        {
            int res = tier >= 3 ? 256 : (tier == 2 ? 128 : 64); bool on = tier >= 1; bool interiorOn = tier >= 2; bool interiorAny = false; // Разрешение/включение.
            for (int i = 0; i < _probes.Count; i++) // По пробам.
            {
                ReflectionProbe p = _probes[i]; if (p == null) continue; // Пропускаем уничтоженные.
                bool interior = p.importance >= 2 || p.name.IndexOf("Cabin", System.StringComparison.OrdinalIgnoreCase) >= 0; // Проба салона броневика.
                p.mode = ReflectionProbeMode.Realtime; p.refreshMode = ReflectionProbeRefreshMode.ViaScripting; p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces; // Режим.
                p.resolution = res; p.enabled = on && (!interior || interiorOn); // Разрешение и вкл/выкл.
                if (interior && p.enabled) interiorAny = true; // Салонная проба активна.
            }
            ProbesEnabledNow = on; InteriorProbeEnabledNow = interiorAny; // Публичное состояние.
        }

        // --- v0.65: объёмные конусы-столбы фар ОТКЛЮЧЕНЫ ---
        // Раньше здесь создавались 2 больших аддитивных цилиндра VolumetricBeam_*, которые на High/Ultra превращались
        // в непрозрачный жёлтый столб перед капотом. Теперь свет фар дают 4 реальных Spot Light из линз + Emission
        // на стёклах 4 круглых фар; списки оставлены пустыми для совместимости публичного API (BeamCount/BeamIntensityNow).
        void BuildVolumetricBeams()
        {
            _beams.Clear(); _beamLights.Clear(); _beamRanges.Clear(); BeamIntensityNow = 0f; // Никаких мешей-лучей.
        }

        // --- Рассеивание солнца в атмосфере (мягкий аддитивный ореол вокруг направления на солнце) ---
        void BuildSunGlow()
        {
            Shader sh = Shader.Find("LunarVan/VolumetricSunGlow"); if (sh == null) return; // Шейдер не найден.
            _glowMat = new Material(sh) { name = "VolumetricSunGlowMat" }; if (_glowMat.HasProperty("_Color")) _glowMat.SetColor("_Color", new Color(1f, 0.80f, 0.58f, 1f)); if (_glowMat.HasProperty("_Intensity")) _glowMat.SetFloat("_Intensity", 0f); _glowMat.renderQueue = 2980; // Материал.
            Vector3 sunDir = new Vector3(0.80f, 0.16f, 0.56f).normalized; // То же направление, что у SunDisc/SunLight в WorldBootstrap.BuildSky.
            GameObject quad = RuntimeKit.Primitive(PrimitiveType.Quad, "VolumetricSunGlow", transform, sunDir * 11800f, Vector3.one * 3600f, _glowMat, 0, false); // Квад далеко в небе.
            _sunGlow = quad.GetComponent<Renderer>(); if (_sunGlow != null) { _sunGlow.shadowCastingMode = ShadowCastingMode.Off; _sunGlow.receiveShadows = false; _sunGlow.enabled = false; } // Без теней.
        }

        void LateUpdate()
        {
            if (_world == null) return; // Не инициализировано.
            int tier = EnvironmentQuality.Tier; // Текущий пресет.
            if (tier != _lastTier) { _lastTier = tier; RefreshProbeList(); _probeTimer = 0f; } // Смена качества.
            // --- v0.65: объёмные меши-лучи фар отсутствуют (без «жёлтого столба»); ореол солнца по-прежнему по качеству ---
            BeamIntensityNow = 0f; // Совместимость API: лучей-столбов нет ни на одном пресете.
            float targetGlow = tier >= 3 ? 0.85f : (tier == 2 ? 0.62f : (tier == 1 ? 0.20f : 0f)); // Яркость ореола солнца.
            float fogBoost = Mathf.Clamp01((_world.StormManager != null ? _world.StormManager.StormVisual : 0f)); // В спокойную погоду ореол заметнее.
            SunGlowIntensityNow = targetGlow * (1f - fogBoost); // v0.72: в плотную песчаную бурю солнечный ореол полностью скрыт.
            if (_glowMat != null) _glowMat.SetFloat("_Intensity", SunGlowIntensityNow); // В материал.
            if (_sunGlow != null) // Ореол всегда обращён к основной камере.
            {
                _sunGlow.enabled = SunGlowIntensityNow > 0.01f; Camera cam = PlayerNicknameTag.FindFaceCameraCached(0.5f); if (cam != null && _sunGlow.enabled) _sunGlow.transform.rotation = Quaternion.LookRotation(_sunGlow.transform.position - cam.transform.position, Vector3.up); // Билборд (v1.11: камера из кэша, без Camera.allCameras каждый кадр).
            }
            // --- Периодическое обновление Reflection Probes (High/Ultra — каждые 2.5 с, Medium — раз в 8 с, Low — выкл) ---
            _probeTimer -= Time.unscaledDeltaTime; // Реальное время (работает и при паузе).
            if (_probeTimer <= 0f) // Пора обновить очередную пробу (round-robin: одна кубическая карта за тик — без пиков кадра и просадок FPS).
            {
                _probeTimer = tier >= 2 ? 3.0f : (tier == 1 ? 7f : 3f); // Интервал между пробами.
                RefreshProbeList(); // Пробы могли появиться позже (новая экспедиция/сцена) или исчезнуть при перелёте.
                if (tier >= 1 && _probes.Count > 0) // На Среднем/Высоком/Ультра рендерим кубические карты по очереди.
                {
                    for (int attempt = 0; attempt < _probes.Count; attempt++) // Ищем следующую активную пробу.
                    {
                        _probeCursor = (_probeCursor + 1) % _probes.Count; ReflectionProbe p = _probes[_probeCursor]; if (p == null || !p.enabled || !p.gameObject.activeInHierarchy) continue; // Пропускаем выключенные.
                        p.RenderProbe(); ProbeRenderCount++; break; // Одна проба за тик.
                    }
                }
            }
        }
    }
}
