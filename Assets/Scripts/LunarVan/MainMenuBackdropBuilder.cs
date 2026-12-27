using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Audio;

namespace LunarVan
{
    /// <summary>
    /// v0.90: живой 3D-фон главного меню.
    /// Сохраняет композицию (левая панель UI, звёздное небо, Земля, броневик справа внизу), добавляет:
    /// экспоненциальный туман и мягкий горизонт с дальними горами/кратерами, туманность Млечного Пути,
    /// голубое свечение атмосферы Земли, актуальный LunarRover.prefab с тёплыми фарами и янтарными габаритами,
    /// раскалённый багровый метеорит на 30% пути от правого верхнего угла к броневику с левитацией и огненно-дымным шлейфом.
    /// </summary>
    public static class MainMenuBackdropBuilder
    {
        const float RefAspect = 16f / 9f; // Композиция кадра рассчитана на 16:9.
        const float HorizonY = 2.0f; // Верх лунной поверхности.

        // ---------------- Точка входа: вызывает MainMenuController.BuildBackdrop ----------------
        public static void Build(Transform root)
        {
            // --- Камера (та же позиция/ракурс, что и раньше — композиция кадра сохранена) ---
            GameObject camGo = new GameObject("MenuCamera");
            camGo.transform.SetParent(root, false);
            camGo.transform.position = new Vector3(0f, 2.9f, -8f);
            camGo.transform.rotation = Quaternion.Euler(-3f, 0f, 0f);
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 55f; cam.nearClipPlane = 0.08f; cam.farClipPlane = 4000f;
            cam.clearFlags = CameraClearFlags.Skybox; cam.allowHDR = true; cam.allowMSAA = true;
            camGo.AddComponent<AudioListener>();
            Vector3 camPos = camGo.transform.position;
            Vector3 fwd = camGo.transform.forward;
            Vector3 up = camGo.transform.up;
            Vector3 right = camGo.transform.right;
            Quaternion screenRot = Quaternion.LookRotation(fwd, up); // Плоскость XY = экран (X вправо, Y вверх).

            // --- Звёздный скайбокс (углубляем экспозицию) ---
            Texture2D stars = Resources.Load<Texture2D>("Prototype/starfield");
            Shader skyShader = Shader.Find("Skybox/Panoramic");
            if (skyShader != null && stars != null)
            {
                Material sky = new Material(skyShader) { name = "MenuSkyStars" };
                sky.SetTexture("_MainTex", stars);
                sky.SetFloat("_Mapping", 1f); sky.SetFloat("_ImageType", 0f); sky.SetFloat("_Exposure", 0.40f); // v0.90: статичные звёзды приглушены — основной слой звёзд теперь плывёт по диагонали.
                RenderSettings.skybox = sky;
            }
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.17f, 0.19f, 0.25f);
            // --- v0.90: атмосферный экспоненциальный туман (холодный тёмно-сине-серый) ---
            Color fogCol = new Color(0.060f, 0.085f, 0.130f, 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = 0.0092f;

            // --- Солнце ---
            GameObject lightGo = new GameObject("MenuSun");
            lightGo.transform.SetParent(root, false);
            lightGo.transform.rotation = Quaternion.Euler(38f, -35f, 0f);
            Light sun = lightGo.AddComponent<Light>();
            sun.type = LightType.Directional; sun.color = new Color(1f, 0.93f, 0.82f); sun.intensity = 1.45f; sun.shadows = LightShadows.Soft;

            // --- Дальняя туманность / Млечный Путь (мягкая полупрозрачная подложка поверх скайбокса) ---
            Texture2D nebulaTex = BuildNebulaTexture();
            Material nebulaMat = MakeOverlayMaterial("MenuNebulaMat", nebulaTex, new Color(1f, 1f, 1f, 0.94f), 2900);
            GameObject nebula = CreatePanel(root, "MenuMilkyWay", camPos + fwd * 420f, screenRot, 2f * 420f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * RefAspect * 1.06f, 2f * 420f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.06f, nebulaMat);
            nebula.transform.SetParent(root, true);

            // --- v0.90: медленно плывущий звёздный слой (снизу-слева → вверх-вправо), строго за Луной: рельеф перекрывает его по глубине ---
            float tanHalfSky = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            const float starDepth = 390f;
            Vector2 starTiling = new Vector2(2.75f, 1.55f);
            float starW = 2f * starDepth * tanHalfSky * RefAspect * 1.22f, starH = 2f * starDepth * tanHalfSky * 1.22f;
            Texture2D starLayerTex = BuildStarLayerTexture(1024);
            Material starLayerMat = MakeOverlayMaterial("MenuStarDriftMat", starLayerTex, new Color(0.78f, 0.84f, 0.95f, 0.86f), 2905);
            GameObject starPanel = CreatePanel(root, "MenuStarDrift", camPos + fwd * starDepth, screenRot, starW, starH, starLayerMat);
            // Тайлинг запекаем в UV сетки (Sprites/Default не читает _MainTex_ST); повтор текстуры обеспечивает wrapMode Repeat.
            Mesh starMesh = starPanel.GetComponent<MeshFilter>().sharedMesh;
            starMesh.uv = new[] { new Vector2(0f, 0f), new Vector2(starTiling.x, 0f), new Vector2(starTiling.x, starTiling.y), new Vector2(0f, starTiling.y) };
            MainMenuStarfieldScroll starScroll = starPanel.AddComponent<MainMenuStarfieldScroll>();
            starScroll.Tiling = starTiling; starScroll.PanelSize = new Vector2(starW, starH); starScroll.ScrollSpeed = new Vector2(0.30f, 0.28f);

            // --- Земля (яркая, без воздействия тумана — отдельный unlit-шейдер) ---
            Texture2D earthTex = Resources.Load<Texture2D>("Prototype/earth_albedo");
            Shader earthShader = Shader.Find("LunarVan/MenuUnlitOpaque"); if (earthShader == null) earthShader = Shader.Find("Universal Render Pipeline/Unlit"); if (earthShader == null) earthShader = RuntimeKit.LitShader();
            Material earthMat = new Material(earthShader) { name = "MenuEarthMat" };
            if (earthMat.HasProperty("_MainTex")) earthMat.SetTexture("_MainTex", earthTex);
            if (earthMat.HasProperty("_BaseMap")) earthMat.SetTexture("_BaseMap", earthTex);
            if (earthMat.HasProperty("_Color")) earthMat.SetColor("_Color", Color.white);
            if (earthMat.HasProperty("_BaseColor")) earthMat.SetColor("_BaseColor", Color.white);
            if (earthMat.HasProperty("_Exposure")) earthMat.SetFloat("_Exposure", 1.08f);
            GameObject earth = RuntimeKit.Primitive(PrimitiveType.Sphere, "MenuEarth", root, new Vector3(38f, 24f, 58f), Vector3.one * 9.5f, earthMat, 0, false);
            earth.transform.rotation = Quaternion.Euler(18f, 35f, -22f);
            earth.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            // --- Мягкое голубоватое свечение атмосферы вокруг Земли (два слоя) ---
            Texture2D atmoTex = BuildAtmosphereTexture(256);
            Vector3 earthPos = new Vector3(38f, 24f, 58f);
            Vector3 awayFromCam = (earthPos - camPos).normalized;
            Material atmoMat = MakeOverlayMaterial("MenuEarthAtmoMat", atmoTex, new Color(1.10f, 1.36f, 1.82f, 0.82f), 2920);
            CreatePanel(root, "MenuEarthAtmosphere", earthPos + awayFromCam * 0.6f, screenRot, 15.8f, 15.8f, atmoMat);
            Material atmoHaloMat = MakeOverlayMaterial("MenuEarthAtmoHaloMat", atmoTex, new Color(0.36f, 0.54f, 1.0f, 0.30f), 2910);
            CreatePanel(root, "MenuEarthAtmosphereHalo", earthPos + awayFromCam * 1.1f, screenRot, 23.5f, 23.5f, atmoHaloMat);

            // --- Плоская Луна: сильно вытянута за горизонт, чтобы край растворялся в тумане, а не обрывался ---
            Material moonMat = RuntimeKit.Lit("MenuMoon", Color.white, 0f, 0.08f);
            PlanetTerrain.ApplyRegolithTexture(moonMat, 1969, new Color(0.66f, 0.68f, 0.72f));
            if (moonMat.HasProperty("_BaseMap")) moonMat.SetTextureScale("_BaseMap", new Vector2(26f, 20f));
            GameObject moon = RuntimeKit.Primitive(PrimitiveType.Cube, "MenuMoon", root, new Vector3(0f, 1.5f, 90f), new Vector3(520f, 1f, 400f), moonMat, 0, false);
            moon.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            // --- Дальние мягкие силуэты лунных гор и кратеров вдоль горизонта ---
            BuildHorizonMountains(root);

            // --- Полоса приземной дымки на горизонте: связывает туман на Луне со звёздным небом ---
            Texture2D hazeTex = BuildHazeTexture(256);
            Material hazeMat = MakeOverlayMaterial("MenuHorizonHazeMat", hazeTex, new Color(0.115f, 0.150f, 0.215f, 0.94f), 2930);
            float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            CreatePanel(root, "MenuHorizonHaze", camPos + fwd * 60f, screenRot, 2f * 60f * tanHalf * RefAspect * 1.25f, 60f, hazeMat);

            // --- Передний план: камни у горизонта (как раньше) ---
            RuntimeKit.Kenney("SpaceKit", "rock_largeA", root, new Vector3(-7f, 1.98f, 6f), 2.5f, Quaternion.Euler(0f, 35f, 0f));
            RuntimeKit.Kenney("SpaceKit", "rocks_smallA", root, new Vector3(6.5f, 1.98f, 8f), 2.2f, Quaternion.Euler(0f, -40f, 0f));
            RuntimeKit.Kenney("SpaceKit", "rock_crystals", root, new Vector3(10.5f, 1.93f, 12f), 1.6f, Quaternion.Euler(0f, 15f, 0f));

            // --- Актуальный детализированный броневик LunarRover.prefab с тёплыми фарами и янтарными габаритами ---
            Vector3 roverFocus;
            GameObject rover = BuildMenuRover(root, camPos, fwd, up, out roverFocus);

            // --- Раскалённый метеорит на 30% пути от правого верхнего угла экрана к броневику ---
            BuildMeteor(root, cam, camPos, fwd, up, right, screenRot, roverFocus, rover != null ? rover.transform : null);

            // --- «Живой» фон: вращение Земли, мерцание лавы и красного света ---
            MainMenuBackdropFx fx = root.GetComponent<MainMenuBackdropFx>(); if (fx == null) fx = root.gameObject.AddComponent<MainMenuBackdropFx>();
            if (fx != null)
            {
                fx.Earth = earth.transform;
                Transform meteorT = root.Find("MenuMeteor");
                if (meteorT != null)
                {
                    Light ml = meteorT.GetComponentInChildren<Light>(true); fx.MeteorLight = ml;
                    Renderer mr = meteorT.GetComponentInChildren<Renderer>(true); fx.MeteorRenderer = mr;
                }
            }

            // --- v0.96: бесшовная фоновая музыка меню (два AudioSource + dsp-кроссфейд, группа Music) ---
            BuildMenuMusic(root);
        }

        // v0.96: создаёт объект MenuMusic с двумя AudioSource и контроллером кроссфейд-петли; клип — Assets/Audio/Music/MainMenuMusic.wav.
        static void BuildMenuMusic(Transform root)
        {
            GameObject go = new GameObject("MenuMusic");
            go.transform.SetParent(root, false);
            MainMenuMusicController ctrl = go.AddComponent<MainMenuMusicController>();
            AudioSource a = MakeMusicSource(go.transform, "MenuMusicSourceA");
            AudioSource b = MakeMusicSource(go.transform, "MenuMusicSourceB");
            AudioClip clip = null;
#if UNITY_EDITOR
            clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Music/MainMenuMusic.wav");
#endif
            if (clip == null) clip = Resources.Load<AudioClip>("Audio/Music/MainMenuMusic");
            a.clip = clip; b.clip = clip;
            AudioMixerGroup musicGroup = AudioManager.MusicOutput; // Группа Music MainAudioMixer (если микшер уже доступен в редакторе).
            if (musicGroup != null) { a.outputAudioMixerGroup = musicGroup; b.outputAudioMixerGroup = musicGroup; }
            ctrl.Clip = clip; ctrl.CrossfadeSeconds = 2.8f; ctrl.SourceVolume = 1f; ctrl.SourceA = a; ctrl.SourceB = b;
        }

        static AudioSource MakeMusicSource(Transform parent, string name)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = false; s.spatialBlend = 0f; s.volume = 0f; s.pitch = 1f; s.reverbZoneMix = 0f; s.priority = 0;
            return s;
        }

        // =====================================================================================
        //  БРОНЕВИК
        // =====================================================================================
        static GameObject LoadRoverPrefab()
        {
#if UNITY_EDITOR
            GameObject p = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/LunarRover.prefab");
            if (p != null) return p;
#endif
            GameObject r = Resources.Load<GameObject>("Prototype/Vehicle/LunarRover");
            if (r == null) r = Resources.Load<GameObject>("Prototype/Vehicle/LunarRover_Exterior");
            return r;
        }

        static GameObject BuildMenuRover(Transform root, Vector3 camPos, Vector3 fwd, Vector3 up, out Vector3 focus)
        {
            focus = new Vector3(8.8f, 3.4f, 14.2f);
            GameObject prefab = LoadRoverPrefab();
            if (prefab == null) return null;
            GameObject rover = UnityEngine.Object.Instantiate(prefab, root);
            rover.name = "MenuRover";
            rover.transform.localPosition = Vector3.zero; rover.transform.localRotation = Quaternion.identity; rover.transform.localScale = Vector3.one;
            // В меню броневик — статичный реквизит: отключаем все игровые скрипты/звук/частицы, чтобы не запускались системы машины.
            foreach (MonoBehaviour mb in rover.GetComponentsInChildren<MonoBehaviour>(true)) if (mb != null) mb.enabled = false;
            foreach (AudioSource a in rover.GetComponentsInChildren<AudioSource>(true)) if (a != null) a.enabled = false;
            foreach (ParticleSystem ps in rover.GetComponentsInChildren<ParticleSystem>(true)) if (ps != null) ps.gameObject.SetActive(false);
            // В префабе часть рантайм-примитивов имеет пустые слоты материалов (в игре их подменяет VanRig) — в меню подставляем тёмный металл, чтобы не было розовых «ошибок».
            Material fallbackMetal = RuntimeKit.Lit("MenuRoverFallbackMetal", new Color(0.24f, 0.27f, 0.30f), 0.35f, 0.34f);
            foreach (Renderer r0 in rover.GetComponentsInChildren<Renderer>(true))
            {
                if (r0 == null || r0 is ParticleSystemRenderer) continue;
                Material[] ms = r0.sharedMaterials; bool changed = false;
                for (int mi = 0; mi < ms.Length; mi++) if (ms[mi] == null) { ms[mi] = fallbackMetal; changed = true; }
                if (changed) r0.sharedMaterials = ms;
            }

            rover.transform.localRotation = Quaternion.Euler(0f, -148f, 0f);
            rover.transform.localScale = Vector3.one * 0.72f;
            Bounds b = ComputeActiveBounds(rover);
            Vector3 wantCenter = new Vector3(8.9f, 0f, 14.2f);
            rover.transform.position += new Vector3(wantCenter.x - b.center.x, HorizonY - b.min.y, wantCenter.z - b.center.z);
            b = ComputeActiveBounds(rover);
            focus = b.center + Vector3.up * 0.35f;

            // Свет фар: оставляем только тёплые Spot Light передних фар и включаем их поярче.
            Color warm = new Color(1f, 0.86f, 0.64f, 1f);
            foreach (Light l in rover.GetComponentsInChildren<Light>(true))
            {
                if (l == null) continue;
                bool isHead = l.name.StartsWith("HeadlightBeam");
                l.enabled = isHead;
                if (isHead)
                {
                    l.gameObject.SetActive(true);
                    l.type = LightType.Spot; l.color = warm; l.intensity = 8.5f; l.range = 44f; l.spotAngle = 64f; l.innerSpotAngle = 36f; l.shadows = LightShadows.None;
                }
            }
            // Тёплая подсветка зоны перед машиной (чтобы фары читались на реголите).
            GameObject fillGo = new GameObject("MenuRoverWarmFill");
            fillGo.transform.SetParent(rover.transform, false);
            fillGo.transform.position = rover.transform.TransformPoint(new Vector3(0f, 1.6f, 6.6f));
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Point; fill.color = new Color(1f, 0.80f, 0.52f, 1f); fill.intensity = 3.2f; fill.range = 11f; fill.shadows = LightShadows.None;

            // Мягкие круглые блики на линзах фар и янтарных габаритах (без квадратов).
            Texture2D glowTex = BuildGlowTexture(128);
            Material headGlowMat = MakeOverlayMaterial("MenuRoverHeadlightGlowMat", glowTex, new Color(1.95f, 1.40f, 0.78f, 0.92f), 2960);
            Material amberGlowMat = MakeOverlayMaterial("MenuRoverAmberGlowMat", glowTex, new Color(2.3f, 0.92f, 0.18f, 0.95f), 2962);
            Vector3[] lensLocal = { new Vector3(-1.245f, 1.50f, 4.955f), new Vector3(-0.845f, 1.50f, 4.955f), new Vector3(0.845f, 1.50f, 4.955f), new Vector3(1.245f, 1.50f, 4.955f) };
            string[] lensNames = { "LOuter", "LInner", "RInner", "ROuter" };
            Quaternion screenRot = Quaternion.LookRotation(fwd, up);
            for (int i = 0; i < lensLocal.Length; i++)
            {
                Vector3 wp = rover.transform.TransformPoint(lensLocal[i]);
                GameObject g = CreatePanel(rover.transform, "MenuHeadlightGlow" + lensNames[i], wp + (camPos - wp).normalized * 0.10f, screenRot, 0.94f, 0.94f, headGlowMat);
                g.transform.SetParent(rover.transform, true);
            }
            Vector3[] markerLocal = { new Vector3(-1.44f, 2.02f, 3.60f), new Vector3(1.44f, 2.02f, 3.60f), new Vector3(-1.43f, 2.02f, -4.085f), new Vector3(1.43f, 2.02f, -4.085f), new Vector3(-1.18f, 3.18f, 1.60f), new Vector3(1.18f, 3.18f, 1.60f) };
            string[] markerNames = { "FrontL", "FrontR", "RearL", "RearR", "RoofL", "RoofR" };
            for (int i = 0; i < markerLocal.Length; i++)
            {
                Vector3 wp = rover.transform.TransformPoint(markerLocal[i]);
                GameObject g = CreatePanel(rover.transform, "MenuAmberGlow" + markerNames[i], wp + (camPos - wp).normalized * 0.08f, screenRot, 0.92f, 0.92f, amberGlowMat);
                g.transform.SetParent(rover.transform, true);
            }
            return rover;
        }

        static Bounds ComputeActiveBounds(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            bool has = false; Bounds b = new Bounds(go.transform.position, Vector3.one);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r is ParticleSystemRenderer) continue;
                if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        // =====================================================================================
        //  МЕТЕОРИТ
        // =====================================================================================
        static void BuildMeteor(Transform root, Camera cam, Vector3 camPos, Vector3 fwd, Vector3 up, Vector3 right, Quaternion screenRot, Vector3 roverFocus, Transform roverT)
        {
            // Экранная позиция: 30% пути от правого верхнего угла (1,1) к броневику.
            Vector3 rvp = WorldToViewport(cam, roverFocus, RefAspect);
            float vx = 1f + 0.30f * (rvp.x - 1f);
            float vy = 1f + 0.30f * (rvp.y - 1f);
            const float meteorDepth = 16.5f; // Глубина перед броневиком, чтобы метеорит был в небе на переднем плане.
            Vector3 meteorPos = ViewportToWorld(cam, vx, vy, meteorDepth, RefAspect);
            Vector3 toRover = (roverFocus - meteorPos).normalized;
            Quaternion meteorRot = Quaternion.LookRotation(toRover, up); // Локальный +Z (нос) — точно в броневик.

            GameObject meteor = new GameObject("MenuMeteor");
            meteor.transform.SetParent(root, false);
            meteor.transform.localPosition = meteorPos;
            meteor.transform.localRotation = meteorRot;

            // --- Меш метеорита: оплавленная каплевидная глыба + отколовшиеся куски, два подмеша: тёмная кора и светящаяся лава ---
            Material crustMat = MakeMeteorCrustMaterial();
            Material lavaMat = MakeMeteorLavaMaterial();
            Mesh mesh = BuildMeteorMesh();
            GameObject body = new GameObject("MeteorBody");
            body.transform.SetParent(meteor.transform, false);
            body.transform.localPosition = Vector3.zero; body.transform.localRotation = Quaternion.identity; body.transform.localScale = Vector3.one * 1.22f;
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = body.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { crustMat, lavaMat };
            mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = false;

            // --- Красный Point Light (подсвечивает кору и даёт багровый ореол, Bloom усиливает) ---
            GameObject lightGo = new GameObject("MeteorRedLight");
            lightGo.transform.SetParent(meteor.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.05f, 0.25f);
            Light red = lightGo.AddComponent<Light>();
            red.type = LightType.Point; red.color = new Color(1f, 0.23f, 0.07f, 1f); red.intensity = 3.4f; red.range = 10f; red.shadows = LightShadows.None;

            // --- Раскалённый ореол вокруг метеорита (два мягких круглых слоя, ориентированы на камеру) ---
            Texture2D glowTex = BuildGlowTexture(128);
            Material haloInnerMat = MakeOverlayMaterial("MenuMeteorHaloInnerMat", glowTex, new Color(1.9f, 0.42f, 0.10f, 0.48f), 2948);
            Material haloOuterMat = MakeOverlayMaterial("MenuMeteorHaloOuterMat", glowTex, new Color(0.88f, 0.11f, 0.04f, 0.18f), 2944);
            Vector3 towardCam = (camPos - meteorPos).normalized;
            for (int i = 0; i < 2; i++)
            {
                float size = i == 0 ? 3.4f : 6.2f;
                Vector3 wp = meteorPos - towardCam * (i == 0 ? 0.55f : 0.85f); // Ореол за телом: кора и лавовые трещины остаются читаемыми
                GameObject halo = CreatePanel(root, i == 0 ? "MenuMeteorHaloInner" : "MenuMeteorHaloOuter", wp, screenRot, size, size, i == 0 ? haloInnerMat : haloOuterMat);
                halo.transform.SetParent(meteor.transform, true);
            }

            // --- Постоянный огненно-дымный шлейф и искры: конус частиц смотрит назад, в сторону правого верхнего угла ---
            Material fireMat = RuntimeKit.SoftSparkMaterial("MenuMeteorFireMat"); fireMat.SetColor("_Color", new Color(1.50f, 1.32f, 1.05f, 1f));
            Material smokeMat = RuntimeKit.SoftSparkMaterial("MenuMeteorSmokeMat"); smokeMat.SetColor("_Color", new Color(1f, 1f, 1f, 1f));
            Material emberMat = RuntimeKit.SoftSparkMaterial("MenuMeteorEmberMat"); emberMat.SetColor("_Color", new Color(1.70f, 1.45f, 1.10f, 1f));
            Quaternion backRot = Quaternion.Euler(0f, 180f, 0f); // Конус частиц смотрит назад (родительская -Z, к правому верхнему углу).
            Vector3 tailPos = new Vector3(0f, 0f, -0.98f);
            AddParticleTrail(meteor.transform, "MeteorFireTrail", fireMat, tailPos + new Vector3(0f, 0f, -0.04f), backRot, 0.55f, 0.95f, 1.7f, 2.7f, 0.46f, 0.86f, 40f, 110, 10f, 0.42f, 0.32f, 0.65f, -0.03f, new Color(1.0f, 0.72f, 0.32f, 0.82f),
                new[] { new GradientColorKey(new Color(1.0f, 0.88f, 0.55f), 0f), new GradientColorKey(new Color(1.0f, 0.48f, 0.13f), 0.30f), new GradientColorKey(new Color(0.62f, 0.12f, 0.04f), 0.62f), new GradientColorKey(new Color(0.16f, 0.07f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(0.80f, 0f), new GradientAlphaKey(0.68f, 0.30f), new GradientAlphaKey(0.38f, 0.62f), new GradientAlphaKey(0f, 1f) }, 0.75f, 1.65f, true);
            AddParticleTrail(meteor.transform, "MeteorSmokeTrail", smokeMat, tailPos + new Vector3(0f, 0f, -0.14f), backRot, 1.05f, 1.80f, 1.05f, 1.85f, 0.85f, 1.32f, 20f, 100, 12f, 0.48f, 0.28f, 0.38f, -0.05f, new Color(0.22f, 0.18f, 0.17f, 0.55f),
                new[] { new GradientColorKey(new Color(0.28f, 0.22f, 0.21f), 0f), new GradientColorKey(new Color(0.12f, 0.10f, 0.10f), 0.45f), new GradientColorKey(new Color(0.04f, 0.04f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0.36f, 0.45f), new GradientAlphaKey(0f, 1f) }, 0.80f, 2.15f, true);
            AddParticleTrail(meteor.transform, "MeteorEmbers", emberMat, tailPos + new Vector3(0f, 0f, -0.24f), backRot, 0.50f, 0.90f, 2.6f, 4.6f, 0.08f, 0.17f, 42f, 120, 18f, 0.46f, 0.80f, 1.30f, 0.10f, new Color(1.0f, 0.78f, 0.36f, 1f),
                new[] { new GradientColorKey(new Color(1.0f, 0.90f, 0.62f), 0f), new GradientColorKey(new Color(1.0f, 0.46f, 0.12f), 0.5f), new GradientColorKey(new Color(0.55f, 0.07f, 0.02f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.95f, 0.5f), new GradientAlphaKey(0f, 1f) }, 1.0f, 0.25f, false);

            // --- Плавная синусоидальная левитация: 3 с вверх / 3 с вниз, пара пикселей ---
            MainMenuMeteorFloat fl = meteor.AddComponent<MainMenuMeteorFloat>();
            fl.PeriodSeconds = 6f; fl.Amplitude = 0.04f; fl.ViewCamera = cam;
            fl.AimTarget = roverT; fl.AimFocusLocal = roverT != null ? roverT.InverseTransformPoint(roverFocus) : Vector3.zero; fl.AimDepth = meteorDepth; fl.PathFraction = 0.30f;
        }

        static void AddParticleTrail(Transform parent, string name, Material mat, Vector3 localPos, Quaternion localRot,
            float lifeMin, float lifeMax, float speedMin, float speedMax, float sizeMin, float sizeMax, float rate, int maxParticles,
            float coneAngle, float coneRadius, float noiseStrength, float noiseFreq, float gravity, Color startColor,
            GradientColorKey[] colKeys, GradientAlphaKey[] alphaKeys, float sizeStart, float sizeEnd, bool randomSpin)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos; go.transform.localRotation = localRot; go.transform.localScale = Vector3.one;
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.loop = true; main.playOnAwake = true; main.prewarm = true; main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(startColor);
            main.startRotation = randomSpin ? new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f) : new ParticleSystem.MinMaxCurve(0f, 0f);
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.EmissionModule em = ps.emission; em.enabled = true; em.rateOverTime = rate;
            ParticleSystem.ShapeModule sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = coneAngle; sh.radius = coneRadius; sh.length = 0.12f; sh.rotation = Vector3.zero;
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime; col.enabled = true;
            Gradient g = new Gradient(); g.SetKeys(colKeys, alphaKeys); col.color = new ParticleSystem.MinMaxGradient(g);
            ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime; sol.enabled = true;
            AnimationCurve curve = new AnimationCurve(new Keyframe(0f, sizeStart), new Keyframe(1f, sizeEnd)); sol.size = new ParticleSystem.MinMaxCurve(1f, curve);
            ParticleSystem.NoiseModule noise = ps.noise; noise.enabled = noiseStrength > 0.001f; noise.strength = noiseStrength; noise.frequency = noiseFreq; noise.scrollSpeed = 0.35f; noise.quality = ParticleSystemNoiseQuality.Medium;

            ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard; r.alignment = ParticleSystemRenderSpace.View;
            r.sharedMaterial = mat; r.maxParticleSize = 4f; r.minParticleSize = 0f; r.sortingFudge = 0f;
            r.receiveShadows = false; r.shadowCastingMode = ShadowCastingMode.Off;
            if (Application.isPlaying) ps.Play(false);
        }

        // ---------------- Материалы метеорита ----------------
        static Material MakeMeteorCrustMaterial()
        {
            Material m = RuntimeKit.Lit("MenuMeteorCrust", new Color(0.060f, 0.030f, 0.024f), 0.12f, 0.34f);
            return m;
        }

        static Material MakeMeteorLavaMaterial()
        {
            Material m = new Material(RuntimeKit.LitShader()) { name = "MenuMeteorLava" };
            m.enableInstancing = false;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.50f, 0.055f, 0.018f, 1f));
            if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(0.50f, 0.055f, 0.018f, 1f));
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.28f);
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(5.4f, 0.66f, 0.11f, 1f));
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return m;
        }

        // ---------------- Процедурный меш метеорита: оплавленная глыба, нос +Z, тёмная кора + сеть лавовых трещин ----------------
        static Mesh BuildMeteorMesh()
        {
            List<Vector3> baseVerts = new List<Vector3>();
            List<int> baseTris = new List<int>();
            BuildIcosphere(3, baseVerts, baseTris);

            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> crust = new List<int>();
            List<int> lava = new List<int>();

            // Основная глыба: вытянутая капля, нос +Z (к броневику), рваный хвост -Z (к верхнему правому углу).
            List<Vector3> hull = new List<Vector3>(baseVerts.Count);
            for (int i = 0; i < baseVerts.Count; i++)
            {
                Vector3 d = baseVerts[i];
                float n1 = Mathf.PerlinNoise(d.x * 1.9f + d.z * 0.7f + 13.1f, d.y * 1.9f + d.z * 0.9f + 4.7f) - 0.5f;
                float n2 = Mathf.PerlinNoise(d.x * 4.3f + 5.2f, d.y * 4.3f + d.z * 3.7f + 9.4f) - 0.5f;
                float z = d.z;
                float taper = 1f - 0.50f * Mathf.Clamp01(z) * Mathf.Clamp01(z); // Нос плавно сужается к +Z.
                float bulge = 1f + 0.20f * Mathf.Clamp01(-z); // Хвост массивнее.
                float sx = d.x * (0.66f * taper * bulge) + n1 * 0.17f;
                float sy = d.y * (0.62f * taper * bulge) + n2 * 0.14f;
                float sz = z * 1.28f + n1 * 0.16f + (z > 0f ? 0.08f : -0.05f);
                if (z > 0.55f) sz += (z - 0.55f) * 0.35f;
                hull.Add(AddNoise(new Vector3(sx, sy, sz), 0.05f, i));
            }
            AppendMeteorPart(hull, baseTris, 0.52f, 0.026f, verts, normals, uvs, crust, lava, new Vector3(0.02f, 0.01f, -0.03f));
            // Отколовшиеся куски у хвоста (летят следом, ближе к правому верхнему углу).
            Vector3[] chunkCenters = { new Vector3(0.44f, 0.20f, -1.02f), new Vector3(-0.40f, -0.16f, -1.16f), new Vector3(0.10f, -0.36f, -1.36f), new Vector3(-0.14f, 0.34f, -1.46f), new Vector3(0.30f, -0.08f, -1.66f) };
            float[] chunkScales = { 0.22f, 0.19f, 0.15f, 0.12f, 0.085f };
            List<Vector3> icoLowV = new List<Vector3>(); List<int> icoLowT = new List<int>(); BuildIcosphere(2, icoLowV, icoLowT);
            for (int c = 0; c < chunkCenters.Length; c++)
            {
                List<Vector3> ch = new List<Vector3>(icoLowV.Count);
                for (int i = 0; i < icoLowV.Count; i++)
                {
                    Vector3 d = icoLowV[i];
                    float n = Mathf.PerlinNoise(d.x * 2.3f + c * 4.1f + 2.2f, d.y * 2.3f + d.z * 2.1f + c * 1.7f) - 0.5f;
                    Vector3 p = new Vector3(d.x * chunkScales[c] * 1.5f, d.y * chunkScales[c] * 1.1f, d.z * chunkScales[c] * 1.7f) * (1f + n * 0.5f);
                    ch.Add(AddNoise(chunkCenters[c] + p, 0.015f, i + c * 31));
                }
                AppendMeteorPart(ch, icoLowT, 0.22f, 0.012f, verts, normals, uvs, crust, lava, chunkCenters[c]);
            }

            Mesh mesh = new Mesh { name = "MenuMeteorMesh" };
            mesh.SetVertices(verts); mesh.SetNormals(normals); mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(crust, 0); mesh.SetTriangles(lava, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3 AddNoise(Vector3 p, float amount, int seed)
        {
            float x = Mathf.PerlinNoise(p.x * 3.1f + seed * 0.73f + 1.1f, p.y * 3.1f + p.z * 2.7f + 3.3f) - 0.5f;
            float y = Mathf.PerlinNoise(p.y * 3.3f + seed * 0.41f + 5.7f, p.z * 3.3f + p.x * 1.9f + 7.2f) - 0.5f;
            float z = Mathf.PerlinNoise(p.z * 3.7f + seed * 0.57f + 9.4f, p.x * 3.7f + p.y * 1.3f + 2.6f) - 0.5f;
            return p + new Vector3(x, y, z) * (amount * 2f);
        }

        // 3D-шум для ячеек Вороного (3D-сетка точек): трещины — узкие границы между ближайшими ячейками.
        static float Hash3(int x, int y, int z, int seed)
        {
            float h = Mathf.Sin(x * 127.1f + y * 311.7f + z * 74.7f + seed * 19.19f) * 43758.5453f;
            return h - Mathf.Floor(h);
        }

        static float WorleyEdge(Vector3 p, float cellSize)
        {
            Vector3 q = p / cellSize;
            int ix = Mathf.FloorToInt(q.x), iy = Mathf.FloorToInt(q.y), iz = Mathf.FloorToInt(q.z);
            float d1 = 1e9f, d2 = 1e9f;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int cx = ix + dx, cy = iy + dy, cz = iz + dz;
                        Vector3 fp = new Vector3(
                            cx + 0.15f + 0.7f * Hash3(cx, cy, cz, 1),
                            cy + 0.15f + 0.7f * Hash3(cx, cy, cz, 2),
                            cz + 0.15f + 0.7f * Hash3(cx, cy, cz, 3)) * cellSize;
                        float d = (p - fp).sqrMagnitude;
                        if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) d2 = d;
                    }
                }
            }
            return Mathf.Sqrt(d2) - Mathf.Sqrt(d1);
        }

        // Добавляет часть (плоские грани): тёмная кора или светящаяся лава, если грань лежит на границе ячеек Вороного.
        static void AppendMeteorPart(List<Vector3> partVerts, List<int> partTris, float cellSize, float crackWidth, List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<int> crust, List<int> lava, Vector3 cellBias)
        {
            for (int t = 0; t < partTris.Count; t += 3)
            {
                Vector3 a = partVerts[partTris[t]], b = partVerts[partTris[t + 1]], c = partVerts[partTris[t + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-12f) continue;
                n.Normalize();
                Vector3 center = (a + b + c) / 3f;
                float edge = WorleyEdge(center + cellBias * 0.35f, cellSize);
                bool isLava = edge < crackWidth;
                int baseIndex = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                normals.Add(n); normals.Add(n); normals.Add(n);
                uvs.Add(new Vector2(a.x + a.z * 0.5f, a.y + a.z * 0.35f)); uvs.Add(new Vector2(b.x + b.z * 0.5f, b.y + b.z * 0.35f)); uvs.Add(new Vector2(c.x + c.z * 0.5f, c.y + c.z * 0.35f));
                List<int> target = isLava ? lava : crust;
                target.Add(baseIndex); target.Add(baseIndex + 1); target.Add(baseIndex + 2);
            }
        }

        // Икосаэдр с подразделением (subdiv 0 = 20 граней, 1 = 80, 2 = 320, 3 = 1280).
        static void BuildIcosphere(int subdiv, List<Vector3> verts, List<int> tris)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] v = {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < v.Length; i++) verts.Add(v[i].normalized);
            int[] f = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8, 3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            for (int i = 0; i < f.Length; i++) tris.Add(f[i]);
            for (int s = 0; s < subdiv; s++)
            {
                Dictionary<long, int> cache = new Dictionary<long, int>();
                List<int> next = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Midpoint(a, b, verts, cache), bc = Midpoint(b, c, verts, cache), ca = Midpoint(c, a, verts, cache);
                    next.Add(a); next.Add(ab); next.Add(ca);
                    next.Add(b); next.Add(bc); next.Add(ab);
                    next.Add(c); next.Add(ca); next.Add(bc);
                    next.Add(ab); next.Add(bc); next.Add(ca);
                }
                tris.Clear(); tris.AddRange(next);
            }
        }

        static int Midpoint(int a, int b, List<Vector3> verts, Dictionary<long, int> cache)
        {
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            int idx; if (cache.TryGetValue(key, out idx)) return idx;
            Vector3 p = ((verts[a] + verts[b]) * 0.5f).normalized;
            verts.Add(p); idx = verts.Count - 1; cache[key] = idx; return idx;
        }

        // =====================================================================================
        //  ГОРИЗОНТ: ДАЛЬНИЕ СИЛУЭТЫ ГОР / КРАТЕРОВ
        // =====================================================================================
        static void BuildHorizonMountains(Transform root)
        {
            Material farMat = RuntimeKit.Lit("MenuHorizonRidgeFar", new Color(0.15f, 0.18f, 0.24f), 0f, 0.05f);
            Material nearMat = RuntimeKit.Lit("MenuHorizonRidgeNear", new Color(0.20f, 0.23f, 0.29f), 0f, 0.06f);
            // (x, z, длина, глубина, высота, seed, поворотY)
            float[,] far = {
                { -44f, 140f, 74f, 20f, 12.5f, 101f, -6f }, { 2f, 146f, 80f, 22f, 14.5f, 107f, 4f }, { 48f, 138f, 64f, 18f, 11.0f, 113f, -3f },
                { 94f, 143f, 74f, 20f, 13.0f, 127f, 7f }, { 132f, 150f, 58f, 18f, 9.5f, 131f, 10f }
            };
            float[,] mid = {
                { -24f, 112f, 42f, 12f, 6.4f, 211f, -8f }, { 16f, 106f, 46f, 12f, 7.6f, 223f, 5f }, { 52f, 116f, 44f, 12f, 6.8f, 227f, -4f },
                { 86f, 108f, 48f, 13f, 7.2f, 229f, 8f }, { 118f, 118f, 38f, 11f, 5.5f, 233f, -6f }
            };
            float[,] near = {
                { -10f, 62f, 16f, 7f, 1.5f, 307f, 6f }, { 21f, 68f, 20f, 8f, 2.1f, 311f, -5f }, { 46f, 74f, 24f, 9f, 2.6f, 313f, 8f },
                { 72f, 66f, 22f, 8f, 2.2f, 317f, -7f }, { -34f, 58f, 18f, 7f, 1.8f, 331f, 5f }
            };
            AddRidges(root, far, farMat, "MenuHorizonMountFar");
            AddRidges(root, mid, nearMat, "MenuHorizonMountMid");
            AddRidges(root, near, nearMat, "MenuHorizonCraterRim");
        }

        static void AddRidges(Transform root, float[,] rows, Material mat, string prefix)
        {
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                Mesh mesh = BuildRidgeMesh(rows[i, 2], rows[i, 3], rows[i, 4], 22, (int)rows[i, 5]);
                GameObject go = new GameObject(prefix + "_" + i.ToString("00"));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(rows[i, 0], HorizonY - 0.12f, rows[i, 1]);
                go.transform.localRotation = Quaternion.Euler(0f, rows[i, 6], 0f);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            }
        }

        // Низкополигональный горный хребет: основание на y=0, гребень с рваным профилем; плоские грани.
        static Mesh BuildRidgeMesh(float length, float depth, float height, int seg, int seed)
        {
            Vector3[] crest = new Vector3[seg + 1];
            for (int i = 0; i <= seg; i++)
            {
                float t = i / (float)seg;
                float x = -length * 0.5f + t * length;
                float env = Mathf.Pow(Mathf.Sin(Mathf.PI * t), 0.58f);
                float n = Mathf.PerlinNoise(seed * 0.37f + t * 2.6f, seed * 0.19f + 1.3f);
                float n2 = Mathf.PerlinNoise(t * 7.4f + seed * 0.11f, seed * 0.71f + 4.2f);
                float h = height * env * (0.58f + 0.42f * n) + height * 0.12f * (n2 - 0.5f) * env;
                if (i == 0 || i == seg) h = 0f;
                float zoff = (Mathf.PerlinNoise(t * 1.9f + seed * 2.1f, 3.3f) - 0.5f) * depth * 0.35f;
                float xj = (n2 - 0.5f) * (length / seg) * 0.35f;
                crest[i] = new Vector3(x + xj, Mathf.Max(0f, h), zoff);
            }
            List<Vector3> verts = new List<Vector3>(); List<Vector3> norms = new List<Vector3>(); List<int> tris = new List<int>();
            float halfD = depth * 0.5f;
            for (int i = 0; i < seg; i++)
            {
                Vector3 bf0 = new Vector3(crest[i].x, 0f, -halfD), bf1 = new Vector3(crest[i + 1].x, 0f, -halfD);
                Vector3 bb0 = new Vector3(crest[i].x, 0f, halfD), bb1 = new Vector3(crest[i + 1].x, 0f, halfD);
                Vector3 c0 = crest[i], c1 = crest[i + 1];
                AddFlatTri(verts, norms, tris, bf0, c0, c1, -1f); AddFlatTri(verts, norms, tris, bf0, c1, bf1, -1f);
                AddFlatTri(verts, norms, tris, bb0, bb1, c1, 1f); AddFlatTri(verts, norms, tris, bb0, c1, c0, 1f);
            }
            AddFlatTri(verts, norms, tris, new Vector3(crest[0].x, 0f, -halfD), new Vector3(crest[0].x, 0f, halfD), crest[0], 2f);
            AddFlatTri(verts, norms, tris, new Vector3(crest[seg].x, 0f, -halfD), crest[seg], new Vector3(crest[seg].x, 0f, halfD), 3f);
            Mesh mesh = new Mesh { name = "MenuRidgeMesh" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // sideHint: -1 — передний склон (нормаль к -Z/вверх), +1 — задний, 2/3 — торцы.
        static void AddFlatTri(List<Vector3> verts, List<Vector3> norms, List<int> tris, Vector3 a, Vector3 b, Vector3 c, float sideHint)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-10f) return;
            n.Normalize();
            bool flip = false;
            if (sideHint < -0.5f && sideHint > -1.5f) { if (n.z > 0.05f) flip = true; }
            else if (sideHint > 0.5f && sideHint < 1.5f) { if (n.z < -0.05f) flip = true; }
            else if (sideHint > 1.5f && sideHint < 2.5f) { if (n.x > 0f) flip = true; }
            else if (sideHint > 2.5f) { if (n.x < 0f) flip = true; }
            if (flip) { Vector3 tmp = b; b = c; c = tmp; n = -n; }
            int bi = verts.Count; verts.Add(a); verts.Add(b); verts.Add(c); norms.Add(n); norms.Add(n); norms.Add(n);
            tris.Add(bi); tris.Add(bi + 1); tris.Add(bi + 2);
        }

        // =====================================================================================
        //  ПРОЦЕДУРНЫЕ ТЕКСТУРЫ И МАТЕРИАЛЫ
        // =====================================================================================
        static Material MakeOverlayMaterial(string name, Texture2D tex, Color tint, int queue)
        {
            Shader sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material m = new Material(sh) { name = name, enableInstancing = false };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            m.renderQueue = queue;
            return m;
        }

        static GameObject CreatePanel(Transform parent, string name, Vector3 worldCenter, Quaternion worldRot, float width, float height, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = worldCenter; go.transform.rotation = worldRot;
            float hw = width * 0.5f, hh = height * 0.5f;
            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(hw, -hh, 0f), new Vector3(hw, hh, 0f), new Vector3(-hw, hh, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            return go;
        }

        static float Hash(float x, float y)
        {
            float h = Mathf.Sin(x * 127.1f + y * 311.7f) * 43758.5453f;
            return h - Mathf.Floor(h);
        }

        static float Fbm(float x, float y, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x + i * 17.31f, y + i * 9.17f) * amp;
                norm += amp; x *= 2.03f; y *= 2.03f; amp *= 0.5f;
            }
            return sum / norm;
        }

        // Туманность / Млечный Путь + мелкая звёздная пыль (RGBA, прозрачный фон).
        static Texture2D BuildNebulaTexture()
        {
            const int w = 1024, h = 512;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "MenuNebulaTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[w * h];
            Color deepBlue = new Color(0.09f, 0.14f, 0.36f), violet = new Color(0.33f, 0.21f, 0.52f), teal = new Color(0.06f, 0.27f, 0.42f), warm = new Color(0.50f, 0.36f, 0.42f);
            Color starCol = new Color(0.86f, 0.91f, 1f);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    // Диагональная полоса Млечного Пути из нижней-левой части кадра в верхнюю-правую (к Земле).
                    float warp = (Fbm(u * 3.2f + 1.7f, v * 3.2f + 4.1f, 4) - 0.5f) * 0.085f;
                    float line = 0.28f + (u - 0.24f) * (0.95f - 0.28f) / (1.0f - 0.24f) + warp;
                    float d = Mathf.Abs(v - line);
                    float cloud = Fbm(u * 4.3f + 9.2f, v * 4.3f + 2.8f, 4);
                    float detail = Fbm(u * 9.5f + 3.1f, v * 9.5f + 7.7f, 3);
                    float band = Mathf.Exp(-(d * d) / (2f * 0.085f * 0.085f));
                    float halo = Mathf.Exp(-(d * d) / (2f * 0.23f * 0.23f));
                    float dens = Mathf.Clamp01(band * (0.34f + 0.86f * cloud) + halo * 0.18f * (0.35f + 0.65f * detail));
                    float dust = Mathf.Clamp01((Fbm(u * 6.3f + 17.2f, v * 6.3f + 5.9f, 3) - 0.48f) / 0.20f);
                    dens *= 1f - 0.52f * dust * Mathf.Clamp01(band * 1.45f);
                    Color c = Color.Lerp(deepBlue, teal, Mathf.SmoothStep(0f, 1f, detail));
                    c = Color.Lerp(c, violet, Mathf.SmoothStep(0.25f, 0.78f, cloud));
                    c = Color.Lerp(c, warm, Mathf.Clamp01((Fbm(u * 2.1f + 31f, v * 2.1f + 11f, 3) - 0.5f) * 1.8f) * band * 0.45f);
                    float alpha = Mathf.Clamp01(dens * 0.64f);
                    // Отдельное мягкое облако туманности ближе к центру/Земле.
                    float dx = u - 0.63f, dy = v - 0.59f;
                    float patch = Mathf.Exp(-(dx * dx / (2f * 0.16f * 0.16f) + dy * dy / (2f * 0.14f * 0.14f)));
                    patch *= Mathf.Clamp01((Fbm(u * 5.2f + 21f, v * 5.2f + 13f, 3) - 0.42f) * 2.2f);
                    c = Color.Lerp(c, new Color(0.10f, 0.30f, 0.46f), Mathf.Clamp01(patch * 0.7f));
                    alpha = Mathf.Clamp01(alpha + patch * 0.22f);
                    // Мелкая звёздная пыль (круглые точки, плотнее в полосе Млечного Пути).
                    const float cell = 3.5f;
                    float gx = Mathf.Floor(x / cell), gy = Mathf.Floor(y / cell);
                    float rnd = Hash(gx * 0.731f + 3.1f, gy * 1.337f + 7.7f);
                    float threshold = 0.9960f / (1f + band * 1.15f);
                    if (rnd > threshold)
                    {
                        float ox = (Hash(gx * 2.17f + 1.3f, gy * 0.91f + 4.2f) - 0.5f) * cell;
                        float oy = (Hash(gx * 0.57f + 8.1f, gy * 1.93f + 2.4f) - 0.5f) * cell;
                        float fx = x - gx * cell + ox, fy = y - gy * cell + oy;
                        float dd = fx * fx + fy * fy;
                        float star = Mathf.Exp(-dd / 0.95f) * (0.45f + 0.55f * Hash(gx * 1.7f, gy * 0.3f + 5f));
                        alpha = Mathf.Clamp01(alpha + star * 0.92f);
                        c = Color.Lerp(c, starCol, Mathf.Clamp01(star * 1.6f));
                    }
                    px[y * w + x] = new Color(c.r, c.g, c.b, alpha);
                }
            }
            tex.SetPixels(px); tex.Apply(false, false);
            return tex;
        }

        // Бесшовная (тайлящаяся) текстура звёздного слоя для медленной прокрутки: яркие звёзды + мелкая звёздная пыль.
        static Texture2D BuildStarLayerTexture(int n)
        {
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MenuStarDriftTex", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[n * n];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0f, 0f, 0f, 0f);
            System.Random rng = new System.Random(73192);
            for (int layer = 0; layer < 2; layer++)
            {
                int count = layer == 0 ? 300 : 850; // 0 — яркие звёзды, 1 — мелкая пыль.
                for (int i = 0; i < count; i++)
                {
                    float sx = (float)rng.NextDouble() * n, sy = (float)rng.NextDouble() * n;
                    float mag = (float)rng.NextDouble();
                    float sigma, brightness; Color col;
                    if (layer == 0)
                    {
                        sigma = 0.80f + mag * mag * 1.85f;
                        brightness = 0.50f + 0.42f * Mathf.Pow((float)rng.NextDouble(), 1.7f);
                        float tint = (float)rng.NextDouble();
                        col = tint < 0.25f ? new Color(0.78f, 0.86f, 1f) : (tint > 0.86f ? new Color(1f, 0.92f, 0.82f) : new Color(0.95f, 0.97f, 1f));
                    }
                    else
                    {
                        sigma = 0.45f + mag * 0.55f;
                        brightness = 0.20f + 0.28f * mag;
                        col = new Color(0.80f, 0.87f, 1f);
                    }
                    int rad = Mathf.CeilToInt(sigma * 3.4f);
                    int cx = Mathf.FloorToInt(sx), cy = Mathf.FloorToInt(sy);
                    for (int dy = -rad; dy <= rad; dy++)
                    {
                        int iy = ((cy + dy) % n + n) % n;
                        for (int dx = -rad; dx <= rad; dx++)
                        {
                            int ix = ((cx + dx) % n + n) % n;
                            float ddx = cx + dx - sx, ddy = cy + dy - sy;
                            float d2 = ddx * ddx + ddy * ddy;
                            float g = Mathf.Exp(-d2 / (2f * sigma * sigma)) + 0.16f * Mathf.Exp(-d2 / (2f * (sigma * 2.7f) * (sigma * 2.7f)));
                            float w = Mathf.Clamp01(g * brightness);
                            if (w <= 0.003f) continue;
                            int idx = iy * n + ix; Color c = px[idx]; float a = c.a;
                            float na = Mathf.Clamp01(a + w * (1f - a));
                            if (na > 1e-4f)
                            {
                                px[idx] = new Color((c.r * a + col.r * w * (1f - a)) / na, (c.g * a + col.g * w * (1f - a)) / na, (c.b * a + col.b * w * (1f - a)) / na, na);
                            }
                        }
                    }
                }
            }
            tex.SetPixels(px); tex.Apply(false, false); // Без мип-карт: звёзды остаются чёткими точками, а не размытыми пятнами.
            tex.wrapMode = TextureWrapMode.Repeat; tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        // Вертикальный градиент дымки на горизонте (белый RGB + альфа-профиль).
        static Texture2D BuildHazeTexture(int h)
        {
            const int w = 8;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "MenuHazeTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[w * h];
            const float peak = 0.43f;
            for (int y = 0; y < h; y++)
            {
                float f = (y + 0.5f) / h; float a;
                if (f < peak) a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((f - (peak - 0.24f)) / 0.24f));
                else a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((f - peak) / 0.30f));
                a = Mathf.Pow(Mathf.Clamp01(a), 1.25f);
                for (int x = 0; x < w; x++) px[y * w + x] = new Color(1f, 1f, 1f, a);
            }
            tex.SetPixels(px); tex.Apply(true, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }

        // Круглое мягкое свечение (для ореолов метеорита, фар и габаритов).
        static Texture2D BuildGlowTexture(int n)
        {
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MenuGlowTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.3f) + 0.45f * Mathf.Exp(-(r * r) / (2f * 0.16f * 0.16f));
                    px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
                }
            }
            tex.SetPixels(px); tex.Apply(true, false);
            return tex;
        }

        // Голубая атмосфера Земли: яркое тонкое кольцо у лимба + мягкий ореол наружу.
        static Texture2D BuildAtmosphereTexture(int n)
        {
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MenuAtmoTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color[] px = new Color[n * n];
            Color inner = new Color(0.62f, 0.86f, 1.0f), outer = new Color(0.15f, 0.37f, 0.95f);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float rim = Mathf.Exp(-Mathf.Pow((r - 0.585f) / 0.055f, 2f));
                    float halo = Mathf.Exp(-Mathf.Pow((r - 0.585f) / 0.24f, 2f));
                    float a = rim * 0.92f + halo * 0.42f;
                    a *= Mathf.SmoothStep(1.0f, 0.80f, r); // Плавно гаснет к краю квада.
                    a *= Mathf.SmoothStep(0.47f, 0.56f, r); // Центр закрыт самой Землёй.
                    Color c = Color.Lerp(inner, outer, Mathf.Clamp01((r - 0.585f) / 0.30f));
                    px[y * n + x] = new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
                }
            }
            tex.SetPixels(px); tex.Apply(true, false);
            return tex;
        }

        // =====================================================================================
        //  ПРОЕКЦИЯ (16:9) и РАНТАЙМ-ЭФФЕКТЫ (Bloom + постобработка камеры)
        // =====================================================================================
        static Vector3 WorldToViewport(Camera cam, Vector3 world, float aspect)
        {
            Vector3 lp = cam.transform.InverseTransformPoint(world);
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfH = Mathf.Max(0.001f, tan * lp.z), halfW = halfH * aspect;
            return new Vector3(0.5f + lp.x / (2f * halfW), 0.5f + lp.y / (2f * halfH), lp.z);
        }

        static Vector3 ViewportToWorld(Camera cam, float vx, float vy, float depth, float aspect)
        {
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfH = tan * depth, halfW = halfH * aspect;
            Vector3 local = new Vector3((vx - 0.5f) * 2f * halfW, (vy - 0.5f) * 2f * halfH, depth);
            return cam.transform.TransformPoint(local);
        }

        static Type FindRuntimeType(string fullName)
        {
            Type t = Type.GetType(fullName); if (t != null) return t;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { t = a.GetType(fullName); if (t != null) return t; }
            return null;
        }

        static void SetVolumeParam(object component, string fieldName, object value)
        {
            if (component == null) return;
            FieldInfo f = component.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.Instance); if (f == null) return;
            object param = f.GetValue(component); if (param == null) return;
            PropertyInfo v = param.GetType().GetProperty("value"); if (v == null || !v.CanWrite) return;
            try
            {
                if (value is float && v.PropertyType == typeof(float)) v.SetValue(param, (float)value);
                else if (value is bool && v.PropertyType == typeof(bool)) v.SetValue(param, (bool)value);
                else if (value is Color && v.PropertyType == typeof(Color)) v.SetValue(param, (Color)value);
                else v.SetValue(param, Convert.ChangeType(value, Nullable.GetUnderlyingType(v.PropertyType) ?? v.PropertyType));
            }
            catch (Exception) { }
        }

        /// <summary>
        /// v0.90: включает постобработку камеры меню и глобальный URP Volume с Bloom (через рефлексию, без жёсткой зависимости от asmdef URP).
        /// Вызывается в Awake (BindMaterializedScene / fallback), чтобы не зависеть от сериализации неассетного VolumeProfile.
        /// </summary>
        public static void EnsureRuntimeEffects(Transform menuRoot)
        {
            if (menuRoot == null) return;
            Transform camT = menuRoot.Find("MenuCamera"); Camera cam = camT != null ? camT.GetComponent<Camera>() : null; if (cam == null) return;
            cam.allowHDR = true;
            try
            {
                Type camDataT = FindRuntimeType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData");
                if (camDataT != null)
                {
                    Component data = cam.GetComponent(camDataT); if (data == null) data = cam.gameObject.AddComponent(camDataT);
                    PropertyInfo rp = camDataT.GetProperty("renderPostProcessing"); if (rp != null && rp.CanWrite) rp.SetValue(data, true);
                }
                if (menuRoot.Find("MenuPostFxVolume") != null) return;
                Type volumeT = FindRuntimeType("UnityEngine.Rendering.Volume");
                Type profileT = FindRuntimeType("UnityEngine.Rendering.VolumeProfile");
                Type bloomT = FindRuntimeType("UnityEngine.Rendering.Universal.Bloom");
                if (volumeT == null || profileT == null || bloomT == null) return;
                ScriptableObject profile = ScriptableObject.CreateInstance(profileT); profile.name = "MenuPostFxProfile"; profile.hideFlags = HideFlags.DontSave;
                MethodInfo add = null; foreach (MethodInfo m in profileT.GetMethods(BindingFlags.Public | BindingFlags.Instance)) if (m.Name == "Add" && m.IsGenericMethodDefinition) { add = m; break; }
                if (add == null) return;
                ParameterInfo[] pms = add.GetParameters(); object[] args = new object[pms.Length]; for (int i = 0; i < pms.Length; i++) args[i] = true;
                object bloom = add.MakeGenericMethod(bloomT).Invoke(profile, args);
                SetVolumeParam(bloom, "threshold", 0.72f);
                SetVolumeParam(bloom, "intensity", 0.95f);
                SetVolumeParam(bloom, "scatter", 0.66f);
                SetVolumeParam(bloom, "tint", new Color(1f, 0.93f, 0.89f, 1f));
                SetVolumeParam(bloom, "highQualityFiltering", true);
                GameObject volGo = new GameObject("MenuPostFxVolume");
                volGo.transform.SetParent(menuRoot, false);
                Component vol = volGo.AddComponent(volumeT);
                volumeT.GetProperty("isGlobal")?.SetValue(vol, true);
                volumeT.GetProperty("priority")?.SetValue(vol, 100f);
                volumeT.GetProperty("sharedProfile")?.SetValue(vol, profile);
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] MainMenu Bloom недоступен: " + e.Message); }
        }
    }
}
