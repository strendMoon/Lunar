using System; // Reflection, Action.
using System.Collections; // IEnumerator.
using System.Collections.Generic; // List/HashSet.
using System.IO; // File.
using System.Reflection; // BindingFlags.
using NUnit.Framework; // Атрибуты тестов.
using UnityEngine; // Unity API.
using UnityEngine.SceneManagement; // Загрузка сцены.
using UnityEngine.TestTools; // UnityTest.
using LunarVan; // Проверяемый код игры.

namespace LunarVan.Tests
{
    /// <summary>
    /// v0.60: детализированная ретро-индустриальная кабина (Blender: Bevel/Subdivision Surface/Weighted Normal)
    /// и потолочная панель 4×4 с поручнем. Проверяет новые FBX/prefab, материалы, отказ от 3D-текста в пользу пиктограмм,
    /// сохранность коллайдеров кнопок (Raycast), зелёно-красную индикацию шторок, RenderTexture мониторов и сетевую синхронизацию,
    /// а также сохраняет скриншоты в docs/screenshots/v060_*.png.
    /// </summary>
    public class CockpitV060Tests
    {
        readonly List<string> _errors = new List<string>();
        void OnLog(string condition, string stackTrace, LogType type) { if (type == LogType.Exception || type == LogType.Error) _errors.Add(condition + "\n" + stackTrace); }
        static object Priv(object target, string name, params object[] args) { MethodInfo m = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic); Assert.IsNotNull(m, "Не найден метод " + name); return m.Invoke(target, args); }
        static T Field<T>(object target, string name) { FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); Assert.IsNotNull(f, "Не найдено поле " + name); return (T)f.GetValue(target); }
        static void SetField<T>(object target, string name, T value) { FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); Assert.IsNotNull(f, "Не найдено поле " + name); f.SetValue(target, value); }
        static Transform FindDeep(Transform root, string name) { if (root == null) return null; if (root.name == name) return root; for (int i = 0; i < root.childCount; i++) { Transform r = FindDeep(root.GetChild(i), name); if (r != null) return r; } return null; }
        static int CountRenderers(Transform root) { return root == null ? 0 : root.GetComponentsInChildren<Renderer>(false).Length; }
        static long CountVertices(Transform root)
        {
            long n = 0; if (root == null) return 0;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true)) if (mf != null && mf.sharedMesh != null) n += mf.sharedMesh.vertexCount;
            return n;
        }

        static void AimCameraAtTarget(WorldBootstrap world, Vector3 target)
        {
            PlayerRig pl = world.Player; VanRig van = world.Van;
            if (pl.Mode == PlayerMode.Driving)
            {
                Vector3 camBase = new Vector3(-0.68f, 2.72f, 2.12f); Vector3 localTarget = van.transform.InverseTransformPoint(target);
                Vector3 dir = (localTarget - camBase).normalized; Vector3 e = Quaternion.LookRotation(dir, Vector3.up).eulerAngles;
                float ex = e.x > 180f ? e.x - 360f : e.x, ey = e.y > 180f ? e.y - 360f : e.y;
                SetField(pl, "_driveYaw", Mathf.Clamp(ey, -80f, 80f)); SetField(pl, "_drivePitch", Mathf.Clamp(7f - ex, -28f, 7f + PlayerRig.DriverMaxPitchUpDegrees));
            }
        }

        static void CaptureCamera(Camera cam, string relativePath, int w = 1600, int h = 900)
        {
            try
            {
                RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32); RenderTexture prev = RenderTexture.active;
                cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                string full = Path.GetFullPath(relativePath); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllBytes(full, tex.EncodeToPNG());
                cam.targetTexture = null; RenderTexture.active = prev; UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt);
            }
            catch (Exception e) { Debug.LogWarning("[LunarVanTest] capture failed: " + e.Message); }
        }

        // Временная камера в салоне (без тумана) для крупных планов деталей; cullingMask — всё, кроме слоя Preview.
        static void CaptureInterior(Vector3 pos, Vector3 lookAt, float fov, string relativePath, float nearClip = 0.04f)
        {
            bool oldFog = RenderSettings.fog; float oldDensity = RenderSettings.fogDensity; RenderSettings.fog = false;
            GameObject camGo = new GameObject("CockpitV060ShotCam"); Camera cam = camGo.AddComponent<Camera>();
            cam.transform.position = pos; cam.transform.rotation = Quaternion.LookRotation((lookAt - pos).normalized, Vector3.up);
            cam.fieldOfView = fov; cam.nearClipPlane = nearClip; cam.farClipPlane = 400f; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.02f, 0.025f, 0.035f, 1f); cam.depth = 60f;
            cam.cullingMask = ~(1 << Layers.Preview);
            RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32); cam.targetTexture = rt; cam.Render();
            RenderTexture prev = RenderTexture.active; RenderTexture.active = rt; Texture2D tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
            string full = Path.GetFullPath(relativePath); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllBytes(full, tex.EncodeToPNG());
            RenderTexture.active = prev; cam.targetTexture = null; UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(camGo);
            RenderSettings.fog = oldFog; RenderSettings.fogDensity = oldDensity;
        }

        [UnityTest]
        public IEnumerator CockpitV060_RetroIndustrialBlenderModels_OverheadPanel_PreservesInteractives_AndScreenshots()
        {
            Application.logMessageReceived += OnLog;
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f);
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world);
            VanRig van = world.Van; PlayerRig pl = world.Player; Assert.IsNotNull(van); Assert.IsNotNull(pl);
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; }

            // --- 1. FBX и prefab-ассеты ---
            string cockpitFbx = Path.GetFullPath("Assets/Models/Vehicle/LunarRover_Cockpit.fbx"); string overheadFbx = Path.GetFullPath("Assets/Models/Vehicle/OverheadShutterPanel.fbx");
            Assert.IsTrue(File.Exists(cockpitFbx), "LunarRover_Cockpit.fbx существует"); Assert.Greater(new FileInfo(cockpitFbx).Length, 1_500_000, "Детализированный FBX кабины > 1.5 МБ (сглаженные меши, не low-poly)");
            Assert.IsTrue(File.Exists(overheadFbx), "OverheadShutterPanel.fbx существует"); Assert.Greater(new FileInfo(overheadFbx).Length, 1_000_000, "Детализированный FBX потолочной панели > 1 МБ");
            Assert.IsTrue(File.Exists(Path.GetFullPath("Tools/Blender/retro_kit.py")) && File.Exists(Path.GetFullPath("Tools/Blender/generate_overhead_panel.py")), "Blender-скрипты v0.60 на месте");
            string genText = File.ReadAllText(Path.GetFullPath("Tools/Blender/generate_lunar_cockpit.py"));
            foreach (string token in new[] { "subsurf", "bevel", "CockpitLeather", "add_analog_gauge", "add_stalk" }) Assert.IsTrue(genText.Contains(token), "Генератор кабины использует " + token); string kitText = File.ReadAllText(Path.GetFullPath("Tools/Blender/retro_kit.py")); foreach (string token in new[] { "SUBSURF", "WEIGHTED_NORMAL", "bevel" }) Assert.IsTrue(kitText.ToLowerInvariant().Contains(token.ToLowerInvariant()), "retro_kit использует " + token);
            Assert.IsFalse(genText.Contains("text_curve") || genText.Contains("FONT"), "В генераторе кабины нет 3D-текста");
            GameObject prefab = Resources.Load<GameObject>("Prototype/Vehicle/LunarRover_Cockpit"); Assert.IsNotNull(prefab, "Prefab кабины собран в Resources");
            GameObject oprefab = Resources.Load<GameObject>("Prototype/Vehicle/OverheadShutterPanel"); Assert.IsNotNull(oprefab, "Prefab потолочной панели собран в Resources");

            // --- 2. Биндер: новые модели подключены, старые примитивы скрыты, габариты/детализация ---
            LunarCockpitBinder bind = van.Cockpit; Assert.IsNotNull(bind, "LunarCockpitBinder подключён"); Assert.IsTrue(bind.Applied && bind.ModelInstance != null, "Ретро-кабина из FBX подключена");
            Assert.IsNotNull(bind.DashBody); Assert.IsNotNull(bind.DashPanelFrame); Assert.IsNotNull(bind.ConsoleFrame); Assert.IsNotNull(bind.CrtHousing); Assert.IsNotNull(bind.SteeringWheelModel);
            Assert.Greater(bind.BoundRenderers, 60, "Кабина состоит из десятков детализированных мешей: " + bind.BoundRenderers);
            Assert.GreaterOrEqual(bind.HiddenLegacyCount, 30, "Старые низкополигональные примитивы кабины скрыты: " + bind.HiddenLegacyCount);
            Transform visual = Field<Transform>(van, "_visual"); Transform dash = van.DashboardRoot; Transform console = van.CenterConsoleRoot; Transform wheelPivot = van.SteeringWheelTransform; Transform monitor = van.RadarMonitorRoot;
            Assert.AreEqual(visual, bind.DashBody.parent, "DashBody встроен в Visual"); Assert.AreEqual(dash, bind.DashPanelFrame.parent, "DashPanelFrame встроен в DashboardPanel"); Assert.AreEqual(console, bind.ConsoleFrame.parent, "ConsoleFrame встроен в CenterConsolePanel");
            Assert.AreEqual(dash, bind.CrtHousing.parent, "CrtHousing встроен в DashboardPanel"); Assert.AreEqual(wheelPivot, bind.SteeringWheelModel.parent, "SteeringWheel встроен в пивот руля");
            Vector3 bs = bind.ModelLocalBounds.size; Assert.That(bs.x, Is.InRange(2.6f, 3.2f), "Ширина кабины ~2.9 м: " + bs); Assert.That(bs.z, Is.InRange(0.6f, 1.4f), "Глубина кабины: " + bs);
            long cockpitVerts = 0; foreach (Transform t in new[] { bind.DashBody, bind.DashPanelFrame, bind.ConsoleFrame, bind.CrtHousing, bind.SteeringWheelModel }) cockpitVerts += CountVertices(t);
            Assert.Greater(cockpitVerts, 100_000, "Кабина — детализированная геометрия (Bevel/Subdivision/Weighted Normal), вершин: " + cockpitVerts);

            // --- 3. Потолочная панель 4×4 с поручнем ---
            Assert.IsTrue(bind.OverheadApplied && bind.OverheadInstance != null, "Потолочная панель OverheadShutterPanel подключена");
            Assert.AreEqual(visual, bind.OverheadInstance.transform.parent, "Потолочная панель — дочерняя Visual (едет вместе с броневиком)");
            Assert.Less((bind.OverheadInstance.transform.localPosition - LunarCockpitBinder.OverheadLocalPosition).magnitude, 0.001f, "Крепление под потолком над лобовым стеклом");
            Assert.Greater(bind.OverheadRenderers, 12, "Потолочная панель состоит из десятков деталей: " + bind.OverheadRenderers);
            Assert.Greater(CountVertices(bind.OverheadInstance.transform), 40_000, "Потолочная панель — детализированная геометрия");
            HashSet<string> overheadMats = new HashSet<string>(); foreach (Renderer r in bind.OverheadInstance.GetComponentsInChildren<Renderer>(true)) foreach (Material m in r.sharedMaterials) if (m != null) overheadMats.Add(m.name);
            foreach (string mn in new[] { "CockpitLeather", "CockpitChrome", "CockpitKeyCap", "CockpitKeyGlow", "CockpitAmberGlow", "CockpitRedGlow", "CockpitCyanGlow", "CockpitGreenGlow" }) Assert.IsTrue(overheadMats.Contains(mn), "Потолочная панель использует материал " + mn);
            // v0.87: на панели ровно 10 коллайдеров — по одному на каждую кнопку, сплошного коллайдера корпуса нет.
            Collider[] overheadCols = bind.OverheadInstance.GetComponentsInChildren<Collider>(true);
            Assert.AreEqual(VanRig.OverheadShutterButtonCount, overheadCols.Length, "На потолочной панели 10 коллайдеров кнопок (без сплошного коллайдера корпуса)");
            foreach (Collider oc in overheadCols) { CockpitInteractiveButton ob = oc.GetComponentInParent<CockpitInteractiveButton>(); Assert.IsNotNull(ob, "Коллайдер потолочной панели принадлежит CockpitInteractiveButton"); Assert.AreEqual(Layers.Cockpit, oc.gameObject.layer, "Коллайдер кнопки потолочной панели — слой Cockpit"); Assert.IsTrue(oc.isTrigger, "Коллайдер кнопки потолочной панели — триггер"); }
            Assert.AreEqual(VanRig.OverheadShutterButtonCount, van.OverheadShutterButtons.Count, "На потолочной панели 10 интерактивных кнопок бронешторок");
            Assert.AreEqual(Layers.Van, bind.OverheadInstance.layer, "Корень потолочной панели на слое Van, кнопки — на слое Cockpit");

            // --- 4. Расширенная палитра кабины и отказ от 3D-текста ---
            HashSet<string> cockpitMats = new HashSet<string>(); foreach (Transform t in new[] { bind.DashBody, bind.DashPanelFrame, bind.ConsoleFrame, bind.CrtHousing, bind.SteeringWheelModel }) foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) foreach (Material m in r.sharedMaterials) if (m != null) cockpitMats.Add(m.name);
            foreach (string mn in new[] { "CockpitMetalDark", "CockpitPlasticBeige", "CockpitPlasticOlive", "CockpitSteel", "CockpitRubber", "CockpitAmberGlow", "CockpitAmberDim", "CockpitLeather", "CockpitLeatherWarm", "CockpitStitch", "CockpitChrome", "CockpitDialFace", "CockpitNeedleRed", "CockpitGlass", "CockpitKeyGlow", "CockpitWireBlack" }) Assert.IsTrue(cockpitMats.Contains(mn), "Кабина использует материал " + mn);
            Material glass = null; foreach (Transform t in new[] { bind.DashPanelFrame, bind.CrtHousing }) foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true)) foreach (Material m in r.sharedMaterials) if (m != null && m.name == "CockpitGlass") glass = m;
            Assert.IsNotNull(glass, "Стекло шкал CockpitGlass создано"); Assert.AreEqual(1f, glass.GetFloat("_Surface"), 0.01f, "CockpitGlass — прозрачный URP Lit (Surface=Transparent)");
            Assert.Greater(bind.HiddenLegacyTextCount, 0, "Старые висящие 3D-подписи скрыты");
            Assert.IsFalse(dash.Find("LabelHeadlights").gameObject.activeSelf, "3D-подпись тумблера фар скрыта — вместо неё светящаяся пиктограмма"); Assert.IsFalse(dash.Find("LabelInterior").gameObject.activeSelf, "3D-подпись тумблера салона скрыта");
            Assert.IsFalse(console.Find("ConsoleTitle").gameObject.activeSelf, "3D-заголовок «ЦЕНТРАЛЬНАЯ КОНСОЛЬ» скрыт");
            foreach (CockpitButtonId id in new[] { CockpitButtonId.SideDoor, CockpitButtonId.ResetElectronics, CockpitButtonId.Boost, CockpitButtonId.Horn })
            {
                CockpitInteractiveButton cb = van.GetCockpitButton(id); Transform lbl = cb.transform.Find("Label"); Assert.IsNotNull(lbl, "TextMesh-подпись кнопки " + id + " сохранена в иерархии (совместимость)"); Assert.IsFalse(lbl.gameObject.activeSelf, "Висящая 3D-подпись кнопки " + id + " скрыта — функция показана пиктограммой на легенде");
                Renderer pic = null; foreach (Renderer r in bind.ConsoleFrame.GetComponentsInChildren<Renderer>(true)) if (r.name.IndexOf("KeyGlow", StringComparison.OrdinalIgnoreCase) >= 0) pic = r; Assert.IsNotNull(pic, "В модель консоли встроены светящиеся пиктограммы (CockpitKeyGlow)");
            }
            // v0.87: кнопки бронешторок перенесены на потолочную панель; на нижней консоли кнопки EmergencySeal больше нет.
            bool sealOnLowerConsole = false; foreach (CockpitInteractiveButton lb in console.GetComponentsInChildren<CockpitInteractiveButton>(true)) if (lb.Id == CockpitButtonId.EmergencySeal) sealOnLowerConsole = true;
            Assert.IsFalse(sealOnLowerConsole, "На нижней консоли нет дублирующей кнопки бронешторок EmergencySeal");
            foreach (CockpitButtonId oid in new[] { CockpitButtonId.ArmorWindow1, CockpitButtonId.ArmorWindow2, CockpitButtonId.ArmorWindow3, CockpitButtonId.ArmorWindow4, CockpitButtonId.ArmorWindow5, CockpitButtonId.ArmorWindow6, CockpitButtonId.FrontShutter, CockpitButtonId.DoorShutter, CockpitButtonId.EmergencySeal, CockpitButtonId.OpenAllShutters })
            {
                CockpitInteractiveButton ob = van.GetCockpitButton(oid); Assert.IsNotNull(ob, "Потолочная кнопка " + oid + " существует"); Assert.IsTrue(ob.transform.IsChildOf(bind.OverheadInstance.transform), "Кнопка " + oid + " находится на потолочной панели");
                Transform olbl = ob.transform.Find("Label"); Assert.IsNotNull(olbl, "У потолочной кнопки " + oid + " есть 3D-подпись"); Assert.IsTrue(olbl.gameObject.activeInHierarchy, "Подпись потолочной кнопки " + oid + " видима");
            }
            Assert.IsTrue(van.RadarScreen.StatusLabel.gameObject.activeInHierarchy, "Функциональная строка статуса радара (TextMesh) сохранена"); Transform radarPowerLabel = van.RadarScreen.PowerButton.transform.Find("Label"); Assert.IsNotNull(radarPowerLabel, "TextMesh-подпись кнопки питания радара сохранена в иерархии (совместимость)"); Assert.IsFalse(radarPowerLabel.gameObject.activeSelf, "v0.63: 3D-текст «РАДАР» скрыт с экрана (кнопка-пиктограмма остаётся)");

            // --- 5. Все интерактивные элементы, RenderTexture и индикация шторок ---
            Assert.IsTrue(dash.Find("HermeticLed").gameObject.activeInHierarchy && dash.Find("HermeticLed").GetComponent<Renderer>().enabled, "Индикатор гермозамка активен");
            Assert.IsTrue(dash.Find("GeigerDial").gameObject.activeInHierarchy && dash.Find("GeigerNeedle").gameObject.activeInHierarchy && dash.Find("ChargeSeg0").gameObject.activeInHierarchy, "Гейгер и сегменты заряда активны");
            CockpitRadarScreen radar = van.RadarScreen; Assert.IsNotNull(radar); Assert.IsNotNull(radar.RenderTexture); Assert.AreEqual(200, radar.RenderTexture.width); Assert.AreEqual(150, radar.RenderTexture.height); Assert.AreEqual("LunarVan/RadarNightVision", radar.ScreenMaterial.shader.name, "Шейдер ночного видения/радара сохранён");
            Assert.IsTrue(radar.CompassArrow != null && radar.CompassArrow.IsChildOf(monitor) && radar.PowerButton != null && radar.PowerButton.Collider != null && radar.PowerButton.Collider.enabled, "Компас и кнопка питания радара с коллайдером сохранены");
            van.Power.chargePercent = 70f; yield return null; yield return null;
            RearViewMonitor rv = van.RearView; Assert.IsNotNull(rv); Assert.AreEqual(256, rv.RenderTexture.width); Assert.AreEqual(144, rv.RenderTexture.height); Assert.IsNotNull(rv.ScreenRenderer); Assert.IsTrue(rv.Powered && rv.IsOn, "Ретро-монитор заднего вида с RenderTexture 256×144 работает");
            Assert.AreEqual(17, van.CockpitButtons.Count, "Все 17 механических кнопок/тумблеров на месте (7 ходовых + 10 потолочных бронешторок)");
            foreach (CockpitInteractiveButton b in van.CockpitButtons) { Assert.IsNotNull(b); Assert.IsTrue(b.gameObject.activeInHierarchy, "Кнопка " + b.Id + " активна"); Assert.IsNotNull(b.Collider); Assert.IsTrue(b.Collider.enabled); Assert.IsFalse(string.IsNullOrEmpty(b.Label)); }
            // Зелёно-красная индикация шторок.
            Assert.AreEqual(0, van.OpenWindowCount); Assert.IsTrue(van.CabinHermetic); Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок зелёный при закрытых шторках");
            van.ArmorWindows[0].SetOpen(true); yield return null; yield return null; Assert.AreEqual("DashHermeticOff", van.HermeticLed.sharedMaterial.name, "Гермозамок краснеет при открытой шторке"); Assert.IsFalse(van.CabinHermetic);
            van.ArmorWindows[0].SetOpen(false); yield return null; yield return null; Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок снова зелёный после закрытия шторки");

            // --- 6. Raycast из-за руля + сеть (снимок состояния) ---
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.4f); Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Игрок за рулём"); Camera cam = van.CockpitCamera; Assert.IsNotNull(cam); Assert.IsTrue(cam.enabled);
            CockpitInteractiveButton hornBtn = van.GetCockpitButton(CockpitButtonId.Horn); int hornsBefore = van.HornCount;
            AimCameraAtTarget(world, hornBtn.transform.position); yield return null; yield return null; Assert.AreEqual(hornBtn, pl.AimedCockpitButton(cam), "Raycast водителя попадает в клаксон сквозь новую геометрию"); Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; Assert.AreEqual(hornsBefore + 1, van.HornCount, "Клаксон сработал");
            CockpitInteractiveButton radarBtn = van.GetCockpitButton(CockpitButtonId.RadarPower); AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; Assert.AreEqual(radarBtn, pl.AimedCockpitButton(cam), "Raycast водителя попадает в кнопку питания радара"); bool radarBefore = van.RadarScreenOn; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; Assert.AreNotEqual(radarBefore, van.RadarScreenOn, "Кнопка радара переключает экран");
            if (!van.RadarScreenOn) { AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; pl.TryClickAimedCockpitButton(cam); yield return new WaitForSecondsRealtime(0.3f); } Assert.IsTrue(van.RadarScreenOn, "Экран радара включён для скриншотов");
            // Сетевая синхронизация: открытые лобовые шторки + экран радара применяются из снимка.
            van.SetFrontShutterOpen(true, false); yield return new WaitForSecondsRealtime(0.9f); RadarSet(radar, true);
            VanRig.VehicleNetworkState snap = van.CaptureVehicleNetworkState(); Assert.IsTrue(snap.v024Synced && snap.frontShutterOpen && snap.radarScreenOn, "Снимок сети содержит лобовые шторки и экран радара");
            van.SetFrontShutterOpen(false, false); RadarSet(radar, false); yield return new WaitForSecondsRealtime(0.1f); Assert.IsFalse(van.FrontShutterOpen); Assert.IsFalse(van.RadarScreenOn);
            van.ApplyVehicleNetworkState(snap); yield return new WaitForSecondsRealtime(0.9f); Assert.IsTrue(van.FrontShutterOpen && van.RadarScreenOn && radarBtn.IsLedOn, "Сетевая синхронизация восстанавливает шторки, радар и LED");
            Debug.Log($"[LunarVanTest] v0.60 cockpit ok: renderers={bind.BoundRenderers}, verts={cockpitVerts}, hiddenLegacy={bind.HiddenLegacyCount}, hiddenText={bind.HiddenLegacyTextCount}, overheadRenderers={bind.OverheadRenderers}, overheadVerts={CountVertices(bind.OverheadInstance.transform)}, mats={cockpitMats.Count}+{overheadMats.Count}");

            // --- 7. Скриншоты v0.60 ---
            yield return new WaitForSecondsRealtime(0.2f);
            // Вид водителя по умолчанию (взгляд вперёд/чуть вниз, шторки открыты, радар и монитор заднего вида работают).
            SetField(pl, "_driveYaw", 0f); SetField(pl, "_drivePitch", 0f); yield return null; yield return null;
            CaptureCamera(cam, "docs/screenshots/v060_cockpit_driver.png");
            // Взгляд водителя вверх-вправо на потолочную панель 4×4 с поручнем.
            AimCameraAtTarget(world, van.transform.TransformPoint(new Vector3(-0.20f, 3.06f, 3.02f))); yield return null; yield return null;
            CaptureCamera(cam, "docs/screenshots/v060_overhead_panel_driver.png");
            // Крупные планы.
            Vector3 dashTarget = van.transform.TransformPoint(new Vector3(-0.50f, 2.36f, 2.86f));
            Vector3 dashCam = van.transform.TransformPoint(new Vector3(-0.50f, 2.86f, 2.26f));
            CaptureInterior(dashCam, dashTarget, 54f, "docs/screenshots/v060_cockpit_dashboard.png");
            Vector3 conTarget = van.transform.TransformPoint(new Vector3(0.45f, 2.33f, 2.84f));
            Vector3 conCam = van.transform.TransformPoint(new Vector3(0.45f, 2.78f, 2.32f));
            CaptureInterior(conCam, conTarget, 44f, "docs/screenshots/v060_cockpit_console.png");
            Vector3 crtTarget = van.transform.TransformPoint(new Vector3(-0.475f, 2.50f, 2.87f));
            Vector3 crtCam = van.transform.TransformPoint(new Vector3(-0.475f, 2.92f, 2.48f));
            CaptureInterior(crtCam, crtTarget, 46f, "docs/screenshots/v060_cockpit_crt_radar.png");
            // Для крупных планов руля/потолочной панели временно скрываем IK-руки водителя на руле (как когда он не за рулём).
            Transform driveArms = null; try { driveArms = Field<Transform>(van, "_driveArmsRoot"); } catch (Exception) { driveArms = null; }
            bool armsWasActive = driveArms != null && driveArms.gameObject.activeSelf; if (driveArms != null) driveArms.gameObject.SetActive(false);
            Vector3 wheelTarget = van.transform.TransformPoint(new Vector3(-0.68f, 2.05f, 2.62f));
            Vector3 wheelCam = van.transform.TransformPoint(new Vector3(-0.35f, 2.44f, 1.58f));
            CaptureInterior(wheelCam, wheelTarget, 52f, "docs/screenshots/v060_cockpit_wheel.png");
            Vector3 ohTarget = van.transform.TransformPoint(new Vector3(0f, 3.08f, 3.03f));
            Vector3 ohCam = van.transform.TransformPoint(new Vector3(0f, 2.40f, 1.70f));
            CaptureInterior(ohCam, ohTarget, 66f, "docs/screenshots/v060_overhead_panel.png");
            Vector3 ohCloseTarget = van.transform.TransformPoint(new Vector3(-0.45f, 3.05f, 3.08f));
            Vector3 ohCloseCam = van.transform.TransformPoint(new Vector3(-0.35f, 2.42f, 2.25f));
            CaptureInterior(ohCloseCam, ohCloseTarget, 62f, "docs/screenshots/v060_overhead_panel_closeup.png");
            if (driveArms != null) driveArms.gameObject.SetActive(armsWasActive);
            foreach (string shot in new[] { "v060_cockpit_driver", "v060_overhead_panel_driver", "v060_cockpit_dashboard", "v060_cockpit_console", "v060_cockpit_crt_radar", "v060_cockpit_wheel", "v060_overhead_panel", "v060_overhead_panel_closeup" })
            {
                string p = Path.GetFullPath("docs/screenshots/" + shot + ".png"); Assert.IsTrue(File.Exists(p), "Скриншот сохранён: " + shot); Assert.Greater(new FileInfo(p).Length, 20_000, "Скриншот не пустой: " + shot);
            }
            Debug.Log("[LunarVanTest] v0.60 screenshots ok: 8 снимков в docs/screenshots/v060_*.png");
            Application.logMessageReceived -= OnLog;
            Assert.IsEmpty(_errors, "Во время проверки кабины v0.60 были ошибки:\n" + string.Join("\n---\n", _errors));
        }

        static void RadarSet(CockpitRadarScreen radar, bool on) { radar.SetOn(on, false, true, false); }
    }
}
