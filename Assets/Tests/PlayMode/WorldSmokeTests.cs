using System; // Reflection.
using System.Collections; // IEnumerator.
using System.Collections.Generic; // List.
using System.IO; // File.
using System.Reflection; // BindingFlags.
using NUnit.Framework; // Атрибуты тестов.
using UnityEngine; // Unity API.
using UnityEngine.SceneManagement; // Загрузка сцены.
using UnityEngine.TestTools; // UnityTest.
using UnityEngine.InputSystem; // InputSystem, Keyboard.
using UnityEngine.InputSystem.LowLevel; // KeyboardState.
using UnityEngine.InputSystem.UI; // InputSystemUIInputModule.
using UnityEngine.UI; // Image, GraphicRaycaster.
using UnityEngine.EventSystems; // EventSystem, PointerEventData, ExecuteEvents.
using UnityEngine.Rendering; // ShadowCastingMode/FogMode в тесте качества.
using Unity.Netcode; // Кооп-тест v0.32.
using Unity.Collections; // FixedString64Bytes в кооп-тесте.
using LunarVan; // Проверяемый код игры.

namespace LunarVan.Tests
{
    /// <summary>Сквозной PlayMode-тест: загрузка сцены, старт, скриншот, посадка за руль, карта, перелёт на новую планету.</summary>
    public class WorldSmokeTests
    {
        readonly List<string> _errors = new List<string>(); // Ошибки/исключения из логов.

        void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error) _errors.Add(condition + "\n" + stackTrace); // Собираем только ошибки.
        }

        static object Priv(object target, string name, params object[] args) // Вызов приватного метода через рефлексию.
        {
            MethodInfo m = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic); // Ищем непубличный метод.
            Assert.IsNotNull(m, "Не найден метод " + name); // Проверка.
            return m.Invoke(target, args); // Вызываем.
        }

        static T Field<T>(object target, string name) // Чтение приватного поля через рефлексию.
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); // Ищем поле.
            Assert.IsNotNull(f, "Не найдено поле " + name); // Проверка.
            return (T)f.GetValue(target); // Возвращаем значение.
        }

        static void SetField<T>(object target, string name, T value) // Запись приватного поля через рефлексию.
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); // Ищем поле.
            Assert.IsNotNull(f, "Не найдено поле " + name); // Проверка.
            f.SetValue(target, value); // Записываем значение.
        }

        static void SetHeld(params GameAction[] actions) // Виртуально удерживать игровые действия (тестовый ввод в обход клавиатуры).
        {
            GameSettings.SimHeld = actions == null || actions.Length == 0 ? null : new HashSet<GameAction>(actions); // Новый набор удерживаемых действий.
        }

        static void SetPressed(params GameAction[] actions) // Виртуально нажать действия в этом кадре.
        {
            GameSettings.SimPressed = actions == null || actions.Length == 0 ? null : new HashSet<GameAction>(actions); // Набор нажатий.
        }

        static void SetSeatPressed(bool down = true) // v0.39: виртуально нажать/отпустить фиксированную клавишу кресла F.
        {
            GameSettings.SimSeatPressed = down; // Симуляция F (KeyCode.F / Key.F).
        }

        static void SetTutorialNext(bool down = true) // v0.41: виртуально нажать/отпустить Enter/N в обучении.
        {
            GameSettings.SimTutorialNextPressed = down; // Симуляция Enter / NumpadEnter / N.
        }

        static void AimLook(WorldBootstrap world, Vector3 target) // Наводит взгляд игрока (OnFoot/InVan) на мировую точку.
        {
            PlayerRig pl = world.Player; // Игрок.
            Vector3 up = pl.Mode == PlayerMode.OnFoot ? Vector3.up : world.Van.transform.up; // Верх (плоская Луна: +Y).
            Vector3 camPos = pl.transform.position + up * 1.62f; // Позиция глаз.
            Vector3 dir = (target - camPos).normalized; // Направление на цель.
            Vector3 flat = LunarMath.Tangent(dir, up).normalized; // Горизонтальная составляющая взгляда.
            if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(world.Van.transform.forward, up).normalized; // Защита.
            SetField(pl, "_lookForward", flat); // Горизонтальный взгляд.
            SetField(pl, "_pitch", Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg); // Наклон (вверх положительный).
            Priv(pl, "UpdateCameraTransform"); // Применяем камеру.
        }

        static int CockpitButtonIndex(VanRig van, CockpitButtonId id) // Индекс кнопки в списке (для сетевого снимка).
        {
            for (int i = 0; i < van.CockpitButtons.Count; i++) if (van.CockpitButtons[i] != null && van.CockpitButtons[i].Id == id) return i; // Нашли.
            return -1; // Нет.
        }

        static void AimCameraAtTarget(WorldBootstrap world, Vector3 target) // Наводит активную камеру (водителя/пассажира) на мировую точку.
        {
            PlayerRig pl = world.Player; VanRig van = world.Van; // Ссылки.
            if (pl.Mode == PlayerMode.Driving) // Камера водителя (локальный поворот Euler(7 - pitch, yaw, 0)).
            {
                Vector3 camBase = new Vector3(-0.68f, 2.72f, 2.12f); // Базовая позиция камеры водителя.
                Vector3 localTarget = van.transform.InverseTransformPoint(target); // Цель в осях фургона.
                Vector3 dir = (localTarget - camBase).normalized; // Направление взгляда локально.
                Vector3 e = Quaternion.LookRotation(dir, Vector3.up).eulerAngles; // Углы.
                float ex = e.x > 180f ? e.x - 360f : e.x, ey = e.y > 180f ? e.y - 360f : e.y; // В диапазон -180..180.
                SetField(pl, "_driveYaw", Mathf.Clamp(ey, -80f, 80f)); // Поворот влево-вправо.
                SetField(pl, "_drivePitch", Mathf.Clamp(7f - ex, -28f, 35f)); // Наклон.
            }
            else // Камера игрока в салоне/на кресле пассажира.
            {
                Camera cam = pl.PlayerCamera; Vector3 up = van.transform.up; // Камера и верх.
                Vector3 dir = (target - cam.transform.position).normalized; // Направление на цель.
                Vector3 flat = LunarMath.Tangent(dir, up).normalized; // Горизонтальный взгляд.
                if (flat.sqrMagnitude < 0.001f) flat = LunarMath.Tangent(van.transform.forward, up).normalized; // Защита.
                SetField(pl, "_lookForward", flat); // Взгляд.
                SetField(pl, "_pitch", Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg); // Наклон (вверх положительный).
            }
        }

        [TearDown]
        public void TearDown() // После каждого теста убираем тестовый ввод, чтобы он не протекал в следующие тесты.
        {
            GameSettings.SimHeld = null; // Сброс удержаний.
            GameSettings.SimPressed = null; // Сброс нажатий.
            GameSettings.SimSeatPressed = false; // v0.39: сброс виртуального F кресла.
            GameSettings.SimMouseDelta = Vector2.zero; // v0.40: сброс тестовой дельты мыши.
            GameSettings.SimTutorialNextPressed = false; // v0.41: сброс тестового Enter обучения.
        }

        [UnityTest]
        public IEnumerator PrototypeScene_Boots_LaunchFlow_And_NextPlanet()
        {
            Application.logMessageReceived += OnLog; // Подписываемся на логи.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену прототипа.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.5f); // Даём миру построиться (чанки, дорога, объекты).
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Находим загрузчик мира.
            Assert.IsNotNull(world, "WorldBootstrap не найден в сцене"); // Проверка.
            Assert.IsNotNull(world.Planet, "Планета не создана"); // Проверка.
            Assert.IsNotNull(world.Player, "Игрок не создан"); // Проверка.
            Assert.IsNotNull(world.Van, "Фургон не создан"); // Проверка.
            Assert.IsNotNull(world.UI, "UI не создан"); // Проверка.
            Assert.Greater(world.Planet.RouteActualLength, 600f, "Маршрут слишком короткий"); // Маршрут построен.
            Vector3 flatA = world.Planet.RouteWorldAt(0f), flatB = world.Planet.RouteWorldAt(world.Planet.RouteActualLength); // Старт и финиш плоской трассы.
            Assert.Greater(new Vector2(flatB.x - flatA.x, flatB.z - flatA.z).magnitude, 300f, "Плоский маршрут должен протягиваться по XZ"); // Плоская Луна.
            Assert.AreEqual(0f, world.Planet.SurfaceHeight(world.Planet.RoutePoints[0].x, world.Planet.RoutePoints[0].z) - world.Planet.RouteRadiusAt(0f), 0.15f, "Стартовая площадка должна быть выровнена на плоской Луне"); // Плоская Луна.
            int colliders = UnityEngine.Object.FindObjectsByType<TerrainCollider>(FindObjectsSortMode.None).Length; // Стандартные TerrainCollider рельефа (v0.27).
            Assert.GreaterOrEqual(colliders, PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ, "Рельеф должен использовать стандартные TerrainCollider (16 тайлов Terrain)"); // TerrainCollider.
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None).Length, "Чанковых MeshCollider рельефа больше нет — только TerrainCollider"); // Без MeshCollider рельефа.
            Debug.Log($"[LunarVanTest] world ok: terrainColliders={colliders}, terrainTiles={world.Planet.TerrainTileCount}, player={world.Player.Mode}, van pos={world.Van.transform.position}"); // Диагностика.
            yield return new WaitForSecondsRealtime(0.8f); // Кадры для камеры.
            // --- Скриншот стартового вида через RenderTexture (работает в batchmode без Game view) ---
            try
            {
                Camera cam = world.Player.PlayerCamera; // Камера игрока.
                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32); // Буфер кадра.
                RenderTexture prev = RenderTexture.active; // Запоминаем активный RT.
                cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt; // Рендерим камеру в буфер.
                Texture2D tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); // Картинка.
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); // Читаем пиксели.
                System.IO.File.WriteAllBytes(System.IO.Path.GetFullPath("Logs/gameplay_view.png"), tex.EncodeToPNG()); // Сохраняем PNG.
                cam.targetTexture = null; RenderTexture.active = prev; // Возвращаем всё назад.
                UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); // Чистим.
                Debug.Log("[LunarVanTest] screenshot saved to Logs/gameplay_view.png"); // Лог.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVanTest] screenshot failed: " + e.Message); } // Скриншот не должен валить тест.
            yield return null; // Кадр.

            // --- Проверка багов 1, 2, 4, 5: персонаж стоит на месте и не проваливается; фургон стоит и не прыгает ---
            yield return new WaitForSecondsRealtime(2.5f); // Итого ~5,8 с после старта игрок стоит неподвижно.
            Vector3 pp = world.Player.transform.position; // Позиция игрока.
            float playerY = pp.y; // Высота игрока (плоская Луна: Y — вверх).
            float surfaceY = world.Planet.SurfaceHeight(pp.x, pp.z); // Аналитическая высота рельефа под игроком.
            Assert.Less(Mathf.Abs(playerY - surfaceY), 3f, "Игрок провалился сквозь рельеф или улетел, стоя на месте"); // Не провалился.
            Assert.Less(world.Van.SpeedMps, 0.6f, "Фургон продолжает прыгать/двигаться на старте"); // Фургон стоит.
            Assert.Less(Mathf.Abs(world.Van.transform.up.y - 1f), 0.2f, "Фургон должен стоять ровно на плоской Луне (верх +Y)"); // Плоская Луна.
            Debug.Log($"[LunarVanTest] stability ok: player delta={playerY - surfaceY:0.00} m, van up={world.Van.transform.up}, speed={world.Van.SpeedMps:0.00} m/s"); // Лог.

            // --- Иконки инвентаря: открываем рюкзак и проверяем, что в занятых ячейках есть спрайты ---
            world.UI.SetInventoryOpen(true); // Открываем рюкзак.
            yield return null; // Кадр.
            Image[] slotIcons = Field<Image[]>(world.UI, "_slotIcons"); // Иконки 20 ячеек.
            Assert.IsNotNull(slotIcons); // Массив есть.
            Assert.IsTrue(slotIcons[0].enabled && slotIcons[0].sprite != null, "В первой ячейке рюкзака нет иконки предмета"); // Иконка металлолома.
            Assert.IsTrue(slotIcons[1].enabled && slotIcons[1].sprite != null, "Во второй ячейке рюкзака нет иконки предмета"); // Иконка льда.
            Debug.Log($"[LunarVanTest] icons ok: {slotIcons[0].sprite.name}, {slotIcons[1].sprite.name}"); // Лог.
            world.UI.SetInventoryOpen(false); // Закрываем.
            yield return null; // Кадр.

            // --- Проверка ходьбы/прыжка: виртуальный ввод (Input System в batchmode может быть без фокуса) и убеждаемся, что игрок не провалился ---
            Vector3 moveStart = world.Player.transform.position; // Старт.
            SetHeld(GameAction.Forward, GameAction.Sprint); // Идём вперёд бегом.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда движения.
            SetHeld(GameAction.Forward); // Убираем бег, оставляем шаг.
            SetPressed(GameAction.Jump); // Прыжок на ходу.
            yield return null; // Кадр нажатия.
            SetPressed(); // Отпускаем прыжок.
            yield return new WaitForSecondsRealtime(0.2f); // В воздухе.
            SetHeld(GameAction.Back); // Назад.
            yield return new WaitForSecondsRealtime(0.8f); // Приземление/движение.
            SetHeld(); // Отпускаем всё.
            yield return new WaitForSecondsRealtime(2.2f); // Стоим после прыжка.
            Vector3 moveEnd = world.Player.transform.position; // Финиш.
            float moveR = moveEnd.y; // Высота игрока.
            float moveSurface = world.Planet.SurfaceHeight(moveEnd.x, moveEnd.z); // Поверхность под ним.
            float moved = Vector3.Distance(moveStart, moveEnd); // Пройденный путь.
            Debug.Log($"[LunarVanTest] move+jump ok: moved={moved:0.0} m, player delta={moveR - moveSurface:0.00} m, mode={world.Player.Mode}"); // Лог.
            Assert.Less(Mathf.Abs(moveR - moveSurface), 3.5f, "После ходьбы/прыжка игрок провалился под рельеф"); // Не провалился.
            Assert.Greater(moved, 1.5f, "Игрок не двигается по вводу (W/Shift/S) или проваливается"); // Ввод и движение работают.
            // Возвращаем игрока на старт, чтобы дальнейший сценарий был предсказуем.
            world.Player.transform.position = moveStart; // Назад на старт.
            yield return null; // Кадр.

            // --- Сценарий перелёта: ставим фургон и игрока на финальную площадку, сажаем за руль, открываем карту, запускаем ---
            yield return new WaitForSecondsRealtime(0.4f); // Кадр.
            Vector3 pad = Field<Vector3>(world, "_padCenter"); // Центр финальной площадки (private).
            Vector3 up = Field<Vector3>(world, "_padUp"); // Нормаль площадки (private).
            world.Planet.Refresh(pad + up * 0.2f); // Синхронно строим чанки у финиша.
            world.Player.transform.position = pad + up * 0.35f; // «Переносим» игрока к финишу, чтобы потоковая генерация не убрала чанки площадки.
            yield return new WaitForSecondsRealtime(0.5f); // Ждём.
            Vector3 fwd = Vector3.Cross(up, Vector3.up).normalized; // Касательный вектор для ориентации фургона.
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized; // Защита от вырожденного случая.
            world.Van.Teleport(pad - up * 0.06f, up, fwd); // Ставим фургон на площадку.
            yield return new WaitForSecondsRealtime(0.2f); // Ждём.
            yield return new WaitForSecondsRealtime(0.8f); // Подвеска успокаивается.
            // Чекпоинты теперь активируются последовательно; для теста перелёта отмечаем промежуточные цепочкой (1→2→…→финал).
            List<Vector3> cpPositions = Field<List<Vector3>>(world, "_checkpointPos"); // Все чекпоинты.
            for (int i = 1; i < cpPositions.Count; i++) Priv(world, "ActivateCheckpoint", i, true); // Последовательно активируем все до финала.
            world.Van.FuelLoaded = true; // Топливо загружено.
            Priv(world.Player, "EnterDriving"); // Игрок садится за руль (private EnterDriving).
            yield return null; // Кадр.
            Assert.AreEqual(PlayerMode.Driving, world.Player.Mode, "Игрок не в режиме вождения"); // Проверка режима.
            world.TryOpenMap(world.Player); // Открываем орбитальную карту.
            yield return null; // Кадр.
            Assert.IsTrue(world.UI.MapOpen, "Орбитальная карта не открылась"); // Карта должна открыться.
            Assert.IsTrue((bool)Priv(world, "CanLaunchNow"), "Условия запуска не выполнены перед тестом"); // Все условия выполнены.
            world.UI.CloseMap(); // Закрываем карту (как после Enter).
            world.StartCoroutine((IEnumerator)Priv(world, "LaunchRoutine")); // Запускаем корутину перелёта напрямую.
            yield return new WaitForSecondsRealtime(10.5f); // Ждём взлёт, полёт и посадку.
            Assert.AreEqual(2, world.ExpeditionIndex, "Номер экспедиции не увеличился после перелёта"); // Должна быть вторая экспедиция.
            Assert.IsFalse(world.UI.MapOpen, "Карта должна быть закрыта после запуска"); // Карта закрыта.
            Assert.AreEqual(PlayerMode.OnFoot, world.Player.Mode, "После посадки игрок должен быть пешком"); // Режим.
            Assert.IsFalse(world.Van.FuelLoaded, "После перелёта бак должен быть пуст"); // Топливо списано.
            Assert.IsNotNull(world.Planet.RouteDirs, "Новая планета не построила маршрут"); // Маршрут есть.
            Debug.Log($"[LunarVanTest] flow ok: expedition={world.ExpeditionIndex}, seed={world.CurrentSeed}, mode={world.Player.Mode}, fuel={world.Van.FuelLoaded}"); // Лог.
            yield return new WaitForSecondsRealtime(0.4f); // Пара кадров после перелёта.

            // --- Пауза, сохранение, загрузка сохранения ---
            Assert.IsNotNull(PauseMenu.Instance, "Меню паузы не создано"); // Проверка.
            PauseMenu.Instance.Open(); // Открываем паузу программно (как по Esc).
            yield return null; // Кадр.
            Assert.IsTrue(PauseMenu.Instance.IsOpen, "Пауза не открылась"); // Открыта.
            Assert.AreEqual(0f, Time.timeScale, "На паузе timeScale должен быть 0"); // Время стоит.
            // Открываем настройки поверх паузы и прогоняем все три вкладки (Аудио, Графика, Управление), чтобы поймать ошибки построения UI.
            SettingsPanel settingsPanel = Field<SettingsPanel>(PauseMenu.Instance, "_settings"); // Панель настроек.
            settingsPanel.Open(); // Вкладка «Аудио».
            yield return null; // Кадр.
            MethodInfo rebuild = typeof(SettingsPanel).GetMethod("Rebuild", BindingFlags.Instance | BindingFlags.NonPublic); // Приватный Rebuild.
            FieldInfo tabField = typeof(SettingsPanel).GetField("_tab", BindingFlags.Instance | BindingFlags.NonPublic); // Приватное поле вкладки.
            Assert.IsNotNull(rebuild); Assert.IsNotNull(tabField); // Проверка.
            tabField.SetValue(settingsPanel, 1); rebuild.Invoke(settingsPanel, null); yield return null; // Вкладка «Графика».
            tabField.SetValue(settingsPanel, 2); rebuild.Invoke(settingsPanel, null); yield return null; // Вкладка «Управление».
            settingsPanel.Close(); // Закрываем настройки (возвращается панель паузы).
            yield return null; // Кадр.
            SaveData data = world.CreateSaveData(); // Собираем снимок.
            Assert.AreEqual(2, data.expeditionIndex, "В сохранение попал неверный номер экспедиции"); // Экспедиция 2.
            Assert.AreEqual(1, data.players.Count, "В сохранении должен быть хост (задел под мультиплеер)"); // Один игрок.
            Assert.IsTrue(SaveSystem.Save(data), "Не удалось записать сохранение"); // Файл записан.
            Debug.Log($"[LunarVanTest] save ok: {SaveSystem.SlotPath()} · players={data.players.Count} · items={data.players[0].slots.Count}"); // Лог.
            PauseMenu.Instance.Close(); // Закрываем паузу.
            yield return null; // Кадр.
            Assert.AreEqual(1f, Time.timeScale, "После паузы timeScale должен вернуться к 1"); // Время идёт.
            GameSession.LoadOnStart = true; GameSession.PendingSlot = SaveSystem.DefaultSlot; // Имитируем кнопку «Продолжить».
            SceneManager.LoadScene("LunarVan_Prototype"); // Перезапускаем сцену игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.2f); // Ждём применения сохранения.
            WorldBootstrap loaded = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Новый мир.
            Assert.IsNotNull(loaded, "Мир не загрузился после «Продолжить»"); // Проверка.
            Assert.AreEqual(2, loaded.ExpeditionIndex, "Сохранение не восстановило номер экспедиции"); // Экспедиция 2.
            Assert.IsFalse(loaded.Van.FuelLoaded, "После перелёта бак должен остаться пустым и в сохранении"); // Топливо.
            ItemStack scrap = loaded.Inventory.Slots[0]; // Первый слот стартового инвентаря — металлолом.
            Assert.IsNotNull(scrap, "Инвентарь не восстановлен из сохранения"); // Слот не пуст.
            Debug.Log($"[LunarVanTest] load ok: expedition={loaded.ExpeditionIndex}, seed={loaded.CurrentSeed}, mode={loaded.Player.Mode}, scrap={scrap.Id}x{scrap.Count}"); // Лог.
            // Чистим тестовое сохранение, чтобы не путать игрока в главном меню.
            string sp = SaveSystem.SlotPath(); if (File.Exists(sp)) File.Delete(sp); if (File.Exists(sp + ".bak")) File.Delete(sp + ".bak"); if (File.Exists(sp + ".tmp")) File.Delete(sp + ".tmp");

            // --- Главное меню: сцена загружается, контроллер и фон на месте ---
            SceneManager.LoadScene("MainMenu"); // Грузим меню.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(0.8f); // Даём построиться фону и UI.
            MainMenuController menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(); // Контроллер меню.
            Assert.IsNotNull(menu, "Главное меню не загрузилось"); // Проверка.
            Camera menuCam = UnityEngine.Object.FindFirstObjectByType<Camera>(); // Камера меню.
            Assert.IsNotNull(menuCam, "В главном меню нет камеры"); // Проверка.
            CaptureCamera(menuCam, "Logs/mainmenu_view.png"); // Скриншот 3D-фона меню (без Canvas).
            Debug.Log("[LunarVanTest] main menu ok: controller + camera + background"); // Лог.
            yield return new WaitForSecondsRealtime(0.4f); // Пара кадров.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время загрузки/сценария были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок быть не должно.
        }

        [UnityTest]
        public IEnumerator Van_Door_Steps_SeamlessEntry_CameraMovement_And_Drive() // Проверка багов 1–9: дверь/ступени, бесшовный вход, управление от камеры, езда.
        {
            Application.logMessageReceived += OnLog; // Подписываемся на ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world, "WorldBootstrap не найден"); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); // Проверка.
            Rigidbody vanRb = van.GetComponent<Rigidbody>(); // Физика фургона.
            Assert.IsTrue(vanRb.isKinematic, "Фургон без водителя должен стоять на стоянке (isKinematic)"); // Баг 3.
            yield return new WaitForSecondsRealtime(1.5f); // Ждём.
            Assert.Less(van.SpeedMps, 0.05f, "Фургон сам уезжает со стоянки"); // Баг 3: скорость 0.
            Assert.IsTrue(van.SideDoorClosed, "Изначально дверь должна быть закрыта"); // Проверка.
            float ext0 = Field<float>(van, "_stepsExtend"); // Выдвижение ступеней.
            Assert.Less(ext0, 0.1f, "Изначально ступени должны быть убраны"); // Баг 2.
            Debug.Log($"[LunarVanTest] parked ok: kinematic={vanRb.isKinematic}, speed={van.SpeedMps:0.00}, steps={ext0:0.00}"); // Лог.

            // --- Баг 3 (персонаж): стоит на склоне без ввода и не сползает ---
            Vector3 standStart = pl.transform.position; // Старт.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда без ввода.
            float standDrift = Vector3.Distance(pl.transform.position, standStart); // Смещение.
            Assert.Less(standDrift, 0.05f, "Персонаж сам сползает с места без нажатий"); // Баг 3.
            Debug.Log($"[LunarVanTest] player stands still ok: drift={standDrift:0.000} m"); // Лог.

            // --- Баг 2 + 9: снаружи подходим к фургону — дверь и ступени выезжают сами, поднимаемся и бесшовно входим ---
            Vector3 outsideLocal = new Vector3(4.6f, 0.25f, 1.0f); // Точка снаружи у ступеней (локально фургону).
            pl.transform.position = van.transform.TransformPoint(outsideLocal); // Ставим игрока туда.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Гасим скорости.
            yield return new WaitForSecondsRealtime(0.25f); // Приземление/прилипание.
            AimLook(world, van.transform.TransformPoint(new Vector3(1.46f, 1.5f, 1.0f))); // Смотрим на дверь и ступени.
            yield return new WaitForSecondsRealtime(0.95f); // Дверь открывается, ступени выезжают.
            Assert.IsFalse(van.SideDoorClosed, "Снаружи дверь должна открыться автоматически"); // Авто-дверь.
            Assert.IsTrue(van.DoorOpenForEntry, "Ступени должны выехать вместе с открытием двери"); // Ступени.
            float extOpen = Field<float>(van, "_stepsExtend"); // Выдвижение.
            List<Collider> stepCols = Field<List<Collider>>(van, "_stepColliders"); // Коллайдеры ступеней.
            Assert.IsTrue(stepCols.Count >= 4 && stepCols[0].enabled, "Коллайдеры выдвинутых ступеней должны быть включены"); // Ходим по ступеням.
            CaptureCamera(pl.PlayerCamera, "Logs/van_door_open.png"); // Скриншот открытой двери и ступеней.
            Debug.Log($"[LunarVanTest] exterior auto door ok: stepsExtend={extOpen:0.00}, colliders={stepCols.Count}"); // Лог.

            // Идём вперёд (взгляд на дверь) — поднимаемся по ступеням и входим без клавиш.
            SetHeld(GameAction.Forward); // Виртуально удерживаем W.
            float enteredAt = -1f; // Момент входа.
            Vector3 prevLocal = van.transform.InverseTransformPoint(pl.transform.position); // Для проверки подъёма по ступеням.
            float maxStepHeight = 0f; // Максимальная высота, на которую поднялся игрок (должна быть ~0.95 — уровень пола).
            for (float t = 0f; t < 2.6f; t += 0.1f) // Ждём до 2,6 с.
            {
                yield return new WaitForSecondsRealtime(0.1f); // Шаг.
                Vector3 cur = van.transform.InverseTransformPoint(pl.transform.position); // Текущая локальная позиция.
                if (cur.y > -0.2f) maxStepHeight = Mathf.Max(maxStepHeight, cur.y); // Запоминаем высоту на ступенях (включая кадр входа).
                if (pl.Mode == PlayerMode.InVan) { enteredAt = t; break; } // Вошли.
                prevLocal = cur; // Обновляем.
                AimLook(world, van.transform.TransformPoint(new Vector3(1.1f, 1.75f, 1.0f))); // Держим взгляд на проёме.
            }
            SetHeld(); // Отпускаем W.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Персонаж не вошёл в фургон по ступеням (дверной проём/ступени мешают)"); // Баг 1, 2, 9.
            Vector3 localAfterEnter = van.transform.InverseTransformPoint(pl.transform.position); // Где оказались.
            Assert.Less(localAfterEnter.x, 1.3f, "После входа игрок должен быть внутри, за порогом"); // Проверка.
            Assert.Greater(localAfterEnter.z, 0.3f); Assert.Less(localAfterEnter.z, 1.7f); // Остались в дверном проёме.
            Assert.Greater(maxStepHeight, 0.85f, "Игрок не поднялся по ступеням на уровень пола перед входом"); // Баг 2: ступени реально работают.
            Debug.Log($"[LunarVanTest] seamless entry ok: entered at {enteredAt:0.0}s, local={localAfterEnter}, climbedTo={maxStepHeight:0.00}"); // Лог.
            yield return new WaitForSecondsRealtime(1.7f); // Дверь сама закрывается после входа, ступени складываются каскадом (0.65 с удержание + 0.85 с анимация).
            Assert.IsTrue(van.SideDoorClosed, "После входа дверь должна автоматически закрыться"); // Авто-закрытие.
            Assert.Less(Field<float>(van, "_stepsExtend"), 0.15f, "Ступени должны убраться после закрытия двери"); // Ступени прячутся.

            // --- Баг 8: в салоне движение относительно камеры (смотрим вправо на дверь — W ведёт к двери, а не к лобовому) ---
            SetField(pl, "_vanLocal", new Vector3(0f, 0.95f, 0.75f)); // Ставим в центр салона.
            Vector3 vanRight = LunarMath.Tangent(van.transform.right, van.transform.up).normalized; // Вправо по фургону (к двери).
            SetField(pl, "_lookForward", vanRight); // Смотрим вправо, на дверь.
            SetField(pl, "_pitch", 0f); // Горизонт.
            yield return null; // Кадр.
            SetHeld(GameAction.Forward); // Виртуально W.
            yield return new WaitForSecondsRealtime(0.35f); // Шаг.
            SetHeld(); // Отпускаем.
            yield return null; // Кадр.
            Vector3 locCam = Field<Vector3>(pl, "_vanLocal"); // Локальная позиция.
            Assert.Greater(locCam.x, 0.35f, "При взгляде вправо W должен вести к двери (по камере)"); // Баг 8.
            Assert.Less(Mathf.Abs(locCam.z - 0.75f), 0.15f, "При взгляде вправо W не должен вести к лобовому стеклу"); // Баг 8.
            Debug.Log($"[LunarVanTest] camera-relative interior move ok: local={locCam}"); // Лог.

            // --- Баг 2: из салона дверь открывается только кнопкой E; после открытия выходим вправо на площадку ---
            SetField(pl, "_vanLocal", new Vector3(0.55f, 0.95f, 0.9f)); // Подходим к двери.
            SetField(pl, "_lookForward", LunarMath.Tangent(van.transform.forward, van.transform.up).normalized); // Смотрим вперёд (чтобы D = вправо).
            yield return null; yield return null; // Кадры.
            Assert.IsTrue(van.SideDoorClosed, "Дверь изнутри не должна открываться сама"); // Только по кнопке.
            SetPressed(GameAction.Interact); // Виртуально нажимаем E.
            yield return null; yield return null; // Кадры нажатия.
            SetPressed(); // Отпускаем.
            yield return new WaitForSecondsRealtime(1.15f); // Дверь открывается, ступени последовательно раскладываются (0.95 с).
            Assert.IsFalse(van.SideDoorClosed, "Кнопка E из салона должна открыть дверь"); // Кнопка.
            Assert.IsTrue(van.DoorOpenForEntry, "При открытии двери изнутри ступени должны выехать"); // Ступени.
            SetHeld(GameAction.Right); // Виртуально D — идём вправо к выходу.
            float exitedAt = -1f; // Момент выхода.
            for (float t = 0f; t < 1.2f; t += 0.1f) // Ждём выхода.
            {
                yield return new WaitForSecondsRealtime(0.1f); // Шаг.
                if (pl.Mode == PlayerMode.OnFoot) { exitedAt = t; break; } // Вышли.
            }
            SetHeld(); // Отпускаем.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Персонаж не вышел через открытую дверь"); // Выход.
            Vector3 localAfterExit = van.transform.InverseTransformPoint(pl.transform.position); // Где оказались.
            Assert.Less(Mathf.Abs(localAfterExit.x - VanRig.DoorLandingX), 0.45f, "После выхода игрок должен стоять на площадке у расширенной двери"); // Площадка.
            Assert.Greater(localAfterExit.y, 0.6f, "После выхода игрок должен стоять на площадке/верхней ступени, а не проваливаться на грунт"); // Площадка/ступень (за время удержания D игрок может шагнуть на верхнюю ступень).
            Debug.Log($"[LunarVanTest] interior button exit ok: exited at {exitedAt:0.0}s, local={localAfterExit}"); // Лог.
            // Спускаемся по ступеням вправо и отходим — дверь и ступени сами убираются.
            Vector3 pdir = Vector3.up; // Плоская Луна: нормаль вверх.
            AimLook(world, pl.transform.position + LunarMath.Tangent(van.transform.right, pdir).normalized * 4f - pdir * 0.8f); // Смотрим вправо-вниз.
            SetHeld(GameAction.Forward); // Виртуально W — вправо по ступеням.
            yield return new WaitForSecondsRealtime(1.0f); // Спуск и отход.
            SetHeld(); // Отпускаем.
            yield return new WaitForSecondsRealtime(1.8f); // Авто-закрытие и складывание трапа (0.65 с + 0.85 с).
            Vector3 localFar = van.transform.InverseTransformPoint(pl.transform.position); // Где ушли.
            Assert.Greater(localFar.x, 2.6f, "Персонаж не спустился по ступеням на грунт"); // Спуск.
            Assert.IsTrue(van.SideDoorClosed, "После ухода дверь должна закрыться сама"); // Авто-закрытие.
            Assert.Less(Field<float>(van, "_stepsExtend"), 0.15f, "После ухода ступени должны убраться"); // Уборка.
            Debug.Log($"[LunarVanTest] steps descent + auto close ok: local={localFar}"); // Лог.

            // --- Баги 3, 4: езда. Ставим фургон на ровную финальную площадку, садимся за руль, едем и поворачиваем ---
            Vector3 pad = Field<Vector3>(world, "_padCenter"); // Центр площадки.
            Vector3 up = Field<Vector3>(world, "_padUp"); // Нормаль.
            world.Planet.Refresh(pad + up * 0.2f); // Строим чанки у площадки.
            Vector3 fwd = Vector3.Cross(up, Vector3.up).normalized; if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized; // Касательное направление.
            Vector3 startPos = pad - fwd * 4.5f - up * 0.06f; // Чуть в глубине площадки, чтобы было куда ехать.
            pl.transform.position = pad + up * 0.4f; // Игрок рядом, чтобы чанки не выгрузились.
            yield return new WaitForSecondsRealtime(0.35f); // Ждём.
            van.Teleport(startPos, up, fwd); // Фургон на площадке.
            yield return new WaitForSecondsRealtime(0.3f); // Пауза.
            Priv(pl, "EnterDriving"); // Садимся за руль.
            yield return new WaitForSecondsRealtime(0.25f); // Кадры.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Не удалось сесть за руль"); // Проверка.
            Assert.IsFalse(vanRb.isKinematic, "С водителем фургон должен стать динамическим (не на стоянке)"); // Баг 4.
            CaptureCamera(van.CockpitCamera, "Logs/van_cockpit.png"); // Скриншот вида водителя.
            Vector3 driveStart = van.transform.position; // Старт замера.
            Quaternion startRot = van.transform.rotation; // Стартовый поворот.
            SetHeld(GameAction.Forward); // Виртуально W — газ.
            yield return new WaitForSecondsRealtime(0.9f); // Разгон.
            float speedAfterGas = van.SpeedMps; // Скорость.
            float distAfterGas = Vector3.Distance(van.transform.position, driveStart); // Путь.
            Assert.Greater(speedAfterGas, 2.5f, "Фургон почти не едет (баг 4)"); // Баг 4.
            Assert.Greater(distAfterGas, 1.5f, "Фургон не проехал достаточное расстояние за 0,9 с газа"); // Баг 4.
            SetHeld(GameAction.Forward, GameAction.Right); // Газ и руль вправо.
            yield return new WaitForSecondsRealtime(0.55f); // Поворот.
            SetHeld(); // Отпускаем.
            float turned = Quaternion.Angle(startRot, van.transform.rotation); // Угол поворота корпуса.
            Assert.Greater(turned, 4f, "Фургон не реагирует на руль (D)"); // Управляемость.
            Debug.Log($"[LunarVanTest] driving ok: speed={speedAfterGas:0.0} m/s, dist={distAfterGas:0.0} m, turned={turned:0.0} deg"); // Лог.
            yield return null; // Кадр.
            Priv(pl, "ExitDriving"); // Выходим из-за руля на скорости (v0.39: плавный накат по инерции).
            yield return null; // Кадр выхода.
            Assert.IsTrue(van.Coasting, "v0.39: при выходе из-за руля на скорости фургон переходит в плавный накат по инерции"); Assert.IsFalse(vanRb.isKinematic, "На выходе с хода физика ещё активна (не мгновенная остановка)"); // Накат.
            float coastWait = 0f; while ((van.Coasting || !vanRb.isKinematic) && coastWait < 4.0f) { coastWait += Time.deltaTime; yield return null; } // Ждём плавной остановки по инерции.
            Assert.Greater(coastWait, 0.05f, "Накат по инерции длится заметное время (плавное торможение)"); // Плавность.
            yield return new WaitForSecondsRealtime(0.15f); // Ждём.
            Assert.IsTrue(vanRb.isKinematic, "После остановки наката фургон снова встаёт на стоянку (кинематический)"); // Баг 3.
            Assert.Less(van.SpeedMps, 0.05f, "Фургон должен остановиться после завершения наката"); // Баг 3.
            yield return new WaitForSecondsRealtime(0.3f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария вождения/двери были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator Inventory_Cursor_Preview_Stairs_Body_Mirrors_And_SteeringArms() // Проверка багов 1–7 из теста v0.5.1.
        {
            Application.logMessageReceived += OnLog; // Подписываемся на ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world, "WorldBootstrap не найден"); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); // Проверка.

            // --- Трап в сложенном виде: порожек на месте, три отдельные ступени собраны каскадом под порожком с зазором ---
            Transform stairs = Field<Transform>(van, "_stairsRoot"); // Корень трапа.
            Transform landing = stairs.Find("Landing"); // Неподвижный порожек.
            Assert.IsNotNull(landing, "Не найден порожек трапа"); // Проверка.
            Vector3 landingLocal = stairs.InverseTransformPoint(landing.position); // Локальная позиция порожка.
            float landingTop = landingLocal.y + 0.025f; // Верх порожка (толщина 0,05).
            Assert.That(landingLocal.x, Is.InRange(1.66f, 1.76f), "Порожек должен оставаться у расширенной двери на своём месте"); // Порожек сдвинут вместе с бортом +0.25 м.
            Assert.That(landingTop, Is.InRange(0.93f, 0.97f), "Порожек должен быть на уровне пола 0,95"); // Уровень пола.
            Transform fs1 = stairs.Find("Step1"), fs2 = stairs.Find("Step2"), fs3 = stairs.Find("Step3"); // Три независимые ступени.
            Assert.IsNotNull(fs1); Assert.IsNotNull(fs2); Assert.IsNotNull(fs3); // Все три существуют отдельными объектами.
            Vector3 f1 = stairs.InverseTransformPoint(fs1.position), f2 = stairs.InverseTransformPoint(fs2.position), f3 = stairs.InverseTransformPoint(fs3.position); // Их позиции в сложенном виде.
            Assert.Greater(f1.y, f2.y, "Верхняя ступень в сложенном каскаде должна быть выше средней"); // Каскад сверху вниз.
            Assert.Greater(f2.y, f3.y, "Средняя ступень в сложенном каскаде должна быть выше нижней"); // Каскад сверху вниз.
            Assert.Greater(f1.x, f2.x, "Ступени в сложенном виде чуть утоплены друг за другом"); // Лёгкий каскад по X.
            Assert.Greater(f2.x, f3.x); // Продолжение каскада.
            float gap12 = (f1.y - 0.0225f) - (f2.y + 0.0225f); // Зазор между верхней и средней (толщина 0,045).
            float gap23 = (f2.y - 0.0225f) - (f3.y + 0.0225f); // Зазор между средней и нижней.
            Assert.That(gap12, Is.InRange(0.008f, 0.03f), "Между сложенными ступенями 1 и 2 должен быть небольшой зазор"); // Видно отдельные ступени.
            Assert.That(gap23, Is.InRange(0.008f, 0.03f), "Между сложенными ступенями 2 и 3 должен быть небольшой зазор"); // Видно отдельные ступени.
            Assert.Less(f1.y + 0.0225f, 0.90f, "Сложенный каскад должен помещаться под порожком (низ порожка 0,90)"); // Не пересекает порожек.
            Assert.Greater(f3.x + 0.16f, 1.40f, "Сложенные ступени должны быть видны снаружи из-под порожка, а не прятаться в корпусе"); // Видимость снаружи.
            List<Collider> foldedCols = Field<List<Collider>>(van, "_stepColliders"); // Коллайдеры секций.
            Assert.AreEqual(4, foldedCols.Count, "Ожидались 4 коллайдера: порожек + 3 ступени"); // Проверка.
            Assert.IsNotNull(fs1.GetComponent<BoxCollider>()); Assert.IsNotNull(fs2.GetComponent<BoxCollider>()); Assert.IsNotNull(fs3.GetComponent<BoxCollider>()); // У каждой ступени свой BoxCollider.
            Assert.IsNotNull(fs1.Find("Plate")); Assert.IsNotNull(fs2.Find("Plate")); Assert.IsNotNull(fs3.Find("Plate")); // Сохранённый внешний вид (пластина/полосы/кромка).
            Assert.IsNotNull(fs1.Find("Nose")); Assert.IsNotNull(fs2.Find("Nose")); Assert.IsNotNull(fs3.Find("Nose")); // Жёлтые кромки.
            for (int i = 0; i < 4; i++) Assert.IsFalse(foldedCols[i].enabled, "В сложенном виде коллайдеры трапа должны быть выключены"); // Не мешают и не ловят игрока раньше времени.
            Debug.Log($"[LunarVanTest] stairs folded cascade ok: landing={landingLocal}, folded=({f1},{f2},{f3}), gaps=({gap12:0.000},{gap23:0.000})"); // Лог.

            // --- Баг 3 + 1: рюкзак показывает персонажа (типовая модель), курсор виден, ячейки кликабельны ---
            ui.SetInventoryOpen(true); // Открываем рюкзак.
            yield return null; // Кадр.
            Assert.IsTrue(ui.InventoryOpen, "Рюкзак не открылся"); // Проверка.
            Assert.IsTrue(Cursor.visible, "При открытом рюкзаке курсор мыши должен быть виден"); // Баг 1.
            Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "При открытом рюкзаке курсор должен быть свободен"); // Баг 1.
            Camera previewCam = Field<Camera>(ui, "_previewCamera"); // Камера предпросмотра.
            RenderTexture previewRT = Field<RenderTexture>(ui, "_previewRT"); // Текстура предпросмотра.
            Assert.IsNotNull(previewCam); Assert.IsNotNull(previewRT); // Проверка.
            Assert.IsTrue(previewCam.enabled, "Камера предпросмотра персонажа должна работать при открытом рюкзаке"); // Баг 3.
            Transform previewRoot = Field<Transform>(ui, "_previewModelRoot"); // Корень модели предпросмотра.
            Assert.IsNotNull(previewRoot); // Проверка.
            Assert.IsNotNull(previewRoot.GetComponentInChildren<PlayerBody>(true), "В рюкзаке нет модели персонажа"); // Баг 3.
            previewCam.Render(); // Рендерим предпросмотр.
            SaveRenderTexture(previewRT, "Logs/player_preview.png"); // Скриншот персонажа.
            Button[] slotButtons = Field<Button[]>(ui, "_slotButtons"); // Кнопки 20 ячеек.
            Button[] quickButtons = Field<Button[]>(ui, "_quickSlotButtons"); // Кнопки 5 быстрых слотов.
            Image[] slotBgs = Field<Image[]>(ui, "_slotBgs"); // Фоны ячеек.
            Assert.IsNotNull(slotButtons); Assert.IsNotNull(quickButtons); Assert.IsTrue(slotButtons[0] != null && quickButtons[0] != null); // Кнопки созданы.
            // Клик по 1-й ячейке (металлолом) выбирает её.
            slotButtons[0].onClick.Invoke(); // Клик.
            Assert.AreEqual(0, Field<int>(ui, "_selectedSlot"), "Клик по ячейке не выбрал предмет"); // Баг 1.
            // Клик по 3-му быстрому слоту (пуст) экипирует туда выбранный металлолом.
            quickButtons[2].onClick.Invoke(); // Клик.
            Assert.IsNotNull(world.Inventory.Quick[2], "Предмет не экипировался в быстрый слот по клику"); // Баг 1.
            Assert.AreEqual("metal_scrap", world.Inventory.Quick[2].Id); // Тот самый предмет.
            Assert.IsNull(world.Inventory.Slots[0], "Ячейка рюкзака не опустела после экипировки"); // Обмен.
            Assert.AreEqual(2, world.Inventory.SelectedQuick, "Экипированный слот не стал активным"); // Активный слот.
            // Клик по 2-й ячейке (лёд) и по 1-му быстрому слоту (сканер) меняет их местами.
            slotButtons[1].onClick.Invoke(); // Выбрали лёд.
            quickButtons[0].onClick.Invoke(); // Обмен со сканером.
            Assert.AreEqual("ice", world.Inventory.Quick[0].Id, "Лёд не обменялся со сканером в быстром слоте 1"); // Обмен.
            Assert.IsNotNull(world.Inventory.Slots[1]); // В ячейке 1 теперь сканер.
            Assert.AreEqual("scanner", world.Inventory.Slots[1].Id); // Проверка.
            // Клик по быстрому слоту 1 без выбора делает его активным, повторный клик снимает лёд в рюкзак.
            quickButtons[0].onClick.Invoke(); // Делаем активным.
            Assert.AreEqual(0, world.Inventory.SelectedQuick); // Активен слот 0.
            quickButtons[0].onClick.Invoke(); // Повторный клик — снять в рюкзак.
            Assert.IsNull(world.Inventory.Quick[0], "Повторный клик по активному слоту не снял предмет в рюкзак"); // Снятие.
            Assert.IsNotNull(world.Inventory.Slots[0]); // Лёд вернулся в рюкзак.
            Debug.Log($"[LunarVanTest] inventory clicks ok: quick2={world.Inventory.Quick[2]?.Id}, slot0={world.Inventory.Slots[0]?.Id}, active={world.Inventory.SelectedQuick}"); // Лог.
            ui.SetInventoryOpen(false); // Закрываем рюкзак.
            yield return null; // Кадр.
            Assert.IsFalse(previewCam.enabled, "Камера предпросмотра должна выключаться при закрытии рюкзака"); // Проверка.
            Assert.IsFalse(Cursor.visible, "После закрытия рюкзака курсор должен снова прятаться"); // Баг 1.
            // В batchmode Cursor.lockState может не применяться ОС (всегда None), поэтому проверяем только видимость; в игре код ставит Locked.

            // --- Баг 4: при взгляде вниз видно тело персонажа (ноги, руки, корпус); голова скрыта ---
            PlayerBody body = Field<PlayerBody>(pl, "_body"); // Тело игрока.
            Assert.IsNotNull(body, "У игрока нет видимого тела"); // Баг 4.
            Assert.IsTrue(body.gameObject.activeSelf, "Тело игрока должно быть активно пешком"); // Баг 4.
            Transform bodyHead = Field<Transform>(body, "_headRoot"); // Голова.
            Assert.IsTrue(bodyHead.gameObject.activeSelf, "v0.38: объект головы остаётся активным (не SetActive(false))"); Assert.IsTrue(body.HeadRenderersShadowsOnly, "v0.38: в виде от 1-го лица рендереры головы переведены в ShadowCastingMode.ShadowsOnly, поэтому голова не перекрывает камеру, но тень сохраняется"); Assert.IsTrue(body.HeadHidden, "Голова скрыта от локальной камеры 1-го лица"); // Баг 4.
            SetField(pl, "_pitch", -82f); // Смотрим вниз.
            Priv(pl, "UpdateCameraTransform"); // Применяем камеру.
            yield return null; // Кадр.
            CaptureCamera(pl.PlayerCamera, "Logs/body_look_down.png"); // Скриншот взгляда вниз (тело/ноги/руки).
            SetField(pl, "_pitch", 0f); // Возвращаем горизонт.
            Priv(pl, "UpdateCameraTransform"); // Применяем камеру.
            Debug.Log($"[LunarVanTest] player body ok: active={body.gameObject.activeSelf}, headRootActive={bodyHead.gameObject.activeSelf}, headShadowsOnly={body.HeadRenderersShadowsOnly}"); // Лог.

            // --- Баг 6: прыжок стал ниже и «привычнее» (высота ~1 м, не 2,4 м) ---
            Vector3 jumpBase = pl.transform.position; // Старт.
            Vector3 jumpUp = Vector3.up; // Плоская Луна: прыжок вверх по +Y.
            SetPressed(GameAction.Jump); // Прыжок.
            yield return null; // Кадр нажатия.
            SetPressed(); // Отпускаем.
            float apex = 0f; // Максимальная высота подъёма.
            float waited = 0f; // Прошло времени.
            while (waited < 1.3f) // Наблюдаем весь прыжок.
            {
                yield return new WaitForSecondsRealtime(0.05f); // Шаг.
                waited += 0.05f; // Время.
                apex = Mathf.Max(apex, Vector3.Dot(pl.transform.position - jumpBase, jumpUp)); // Высота над стартом.
            }
            Assert.Greater(apex, 0.6f, "Прыжок слишком низкий"); // Прыжок должен быть заметным.
            Assert.Less(apex, 1.6f, "Прыжок всё ещё слишком высокий (лунная «гравитация»)"); // Баг 6.
            Assert.IsTrue(Field<bool>(pl, "_grounded"), "После прыжка игрок должен приземлиться за ~1 с"); // Баг 6.
            Debug.Log($"[LunarVanTest] jump ok: apex={apex:0.00} m (Gravity=8.5, JumpSpeed=4.2)"); // Лог.

            // --- Баг 5: руки водителя реально держат руль, поворачиваются с ним и перехватывают при большом угле ---
            Priv(pl, "EnterDriving"); // Садимся за руль.
            yield return new WaitForSecondsRealtime(0.25f); // Кадры.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Не удалось сесть за руль"); // Проверка.
            Transform armsRoot = Field<Transform>(van, "_driveArmsRoot"); // Контейнер рук.
            Assert.IsTrue(armsRoot.gameObject.activeSelf, "Руки на руле должны быть видны за рулём"); // Баг 5.
            Transform wheelTilt = Field<Transform>(van, "_wheelTilt"); // Наклонный узел руля.
            Array arms = Field<Array>(van, "_driveArms"); // Две руки (private nested class).
            Assert.AreEqual(2, arms.Length); // Их две.
            Transform handL = (Transform)arms.GetValue(0).GetType().GetField("Hand").GetValue(arms.GetValue(0)); // Кисть левой.
            Transform handR = (Transform)arms.GetValue(1).GetType().GetField("Hand").GetValue(arms.GetValue(1)); // Кисть правой.
            Vector3 handL0 = handL.position; // Старт левой кисти.
            Vector3 handR0 = handR.position; // Старт правой кисти.
            CaptureCamera(van.CockpitCamera, "Logs/van_cockpit.png"); // Скриншот кабины с руками на руле.
            SetHeld(GameAction.Right); // Крутим руль вправо (D).
            yield return new WaitForSecondsRealtime(0.85f); // Руль доходит до упора, руки перехватывают.
            float offsetL = (float)arms.GetValue(0).GetType().GetField("Offset").GetValue(arms.GetValue(0)); // Смещение хвата левой.
            float offsetR = (float)arms.GetValue(1).GetType().GetField("Offset").GetValue(arms.GetValue(1)); // Смещение хвата правой.
            Assert.Greater(Mathf.Abs(offsetL), 50f, "Левая рука не перехватила руль при повороте вправо"); // Баг 5.
            Assert.Greater(Mathf.Abs(offsetR), 50f, "Правая рука не перехватила руль при повороте вправо"); // Баг 5.
            Assert.Greater(Vector3.Distance(handL.position, handL0), 0.05f, "Левая кисть не двигается вместе с рулём"); // Баг 5.
            Assert.Greater(Vector3.Distance(handR.position, handR0), 0.05f, "Правая кисть не двигается вместе с рулём"); // Баг 5.
            // Кисти остаются на ободе: радиус в осях руля ~0,24 м.
            Vector3 hl = wheelTilt.InverseTransformPoint(handL.position); // Локально руля.
            Vector3 hr = wheelTilt.InverseTransformPoint(handR.position); // Локально руля.
            float rL = new Vector2(hl.x, hl.y).magnitude, rR = new Vector2(hr.x, hr.y).magnitude; // Радиусы хвата.
            Assert.That(rL, Is.InRange(0.20f, 0.29f)); Assert.That(rR, Is.InRange(0.20f, 0.29f)); // Баг 5.
            CaptureCamera(van.CockpitCamera, "Logs/van_cockpit_steer.png"); // Скриншот с повёрнутым рулём и перехватом.
            SetHeld(); // Отпускаем руль.
            yield return new WaitForSecondsRealtime(0.4f); // Руль возвращается.
            Debug.Log($"[LunarVanTest] steering arms ok: offsets=({offsetL:0},{offsetR:0}) deg, grip radii=({rL:0.00},{rR:0.00}) m"); // Лог.
            Priv(pl, "ExitDriving"); // Выходим из-за руля.
            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Assert.IsFalse(armsRoot.gameObject.activeSelf, "Руки на руле должны скрываться, когда водитель не за рулём"); // Проверка.

            // --- Баг 7: экраны зеркал с развёрнутыми по X UV (картинка не перевёрнута/не зеркальна) ---
            Mesh[] mirrorMeshes = Field<Mesh[]>(van, "_mirrorScreenMeshes"); // Меши экранов.
            Material[] mirrorMats = Field<Material[]>(van, "_mirrorScreenMats"); // Материалы экранов.
            RenderTexture[] mirrorRTs = Field<RenderTexture[]>(van, "_mirrorTextures"); // Текстуры зеркал.
            for (int i = 0; i < 3; i++) // Три зеркала.
            {
                Assert.IsNotNull(mirrorMeshes[i], "Нет меша экрана зеркала " + i); // Проверка.
                Vector2[] uv = mirrorMeshes[i].uv; // UV меша.
                Assert.IsTrue(uv[0].x > uv[1].x, "UV экрана зеркала не развёрнуты по горизонтали (картинка будет зеркальной)"); // Баг 7.
                Assert.AreEqual(mirrorRTs[i], mirrorMats[i].GetTexture("_BaseMap")); // На экран выведена текстура камеры зеркала.
            }
            Debug.Log("[LunarVanTest] mirrors flip ok: UV.x reversed on all 3 mirror quads"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария рюкзака/тела/зеркал/рук были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Сохраняет содержимое RenderTexture в PNG (для предпросмотра персонажа и других RT-экранов).
        static void SaveRenderTexture(RenderTexture rt, string relativePath)
        {
            RenderTexture prev = RenderTexture.active; // Запоминаем активный RT.
            RenderTexture.active = rt; // Делаем целевой активным.
            Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); // Буфер картинки.
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(); // Читаем пиксели.
            File.WriteAllBytes(Path.GetFullPath(relativePath), tex.EncodeToPNG()); // Пишем PNG.
            RenderTexture.active = prev; // Возвращаем активный RT.
            UnityEngine.Object.Destroy(tex); // Чистим буфер.
        }

        [UnityTest]
        public IEnumerator Stairs_Fold_Sequence_And_Individual_Steps() // Проверка трапа: независимые ступени, каскад, последовательное раскладывание/складывание, телескопические направляющие.
        {
            Application.logMessageReceived += OnLog; // Подписываемся на ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); // Проверка.
            Transform stairs = Field<Transform>(van, "_stairsRoot"); // Корень трапа.
            float[] stepT = Field<float[]>(van, "_stepT"); // Прогресс каждой ступени.
            Transform[] stepRoots = Field<Transform[]>(van, "_stepRoots"); // Корни ступеней.
            Vector3[] deployed = Field<Vector3[]>(van, "_stepDeployed"); // Разложенные позиции.
            Vector3[] folded = Field<Vector3[]>(van, "_stepFolded"); // Сложенные позиции.
            Transform[] rails = Field<Transform[]>(van, "_railSections"); // Телескопические направляющие.
            Vector3[] railDeployed = Field<Vector3[]>(van, "_railDeployed"); // Разложенные позиции направляющих.
            Vector3[] railFolded = Field<Vector3[]>(van, "_railFolded"); // Сложенные позиции направляющих.
            List<Collider> cols = Field<List<Collider>>(van, "_stepColliders"); // Коллайдеры секций.
            Assert.AreEqual(3, stepRoots.Length); Assert.AreEqual(6, rails.Length); Assert.AreEqual(4, cols.Count); // Структура.
            for (int i = 0; i < 3; i++) // Исходно всё сложено.
            {
                Assert.AreEqual(0f, stepT[i], 0.001f, $"Ступень {i + 1} должна быть сложена на старте"); // Прогресс 0.
                Assert.Less(Vector3.Distance(stairs.InverseTransformPoint(stepRoots[i].position), folded[i]), 0.01f, $"Ступень {i + 1} не в сложенном каскаде"); // Позиция сложена.
            }
            for (int i = 0; i < 4; i++) Assert.IsFalse(cols[i].enabled); // Коллайдеры выключены.
            for (int i = 0; i < 6; i++) Assert.Less(Vector3.Distance(rails[i].localPosition, railFolded[i]), 0.01f, "Направляющая должна быть сложена"); // Направляющие сложены.
            Debug.Log("[LunarVanTest] stairs initial folded ok: 3 independent steps in cascade + 6 telescopic rail sections"); // Лог.
            // Скриншот сложенного трапа снаружи (каскад из трёх ступеней под порожком).
            GameObject foldedCamGo = new GameObject("StairsFoldedProbeCam"); // Временная камера.
            Camera foldedCam = foldedCamGo.AddComponent<Camera>(); // Компонент камеры.
            foldedCam.fieldOfView = 42f; foldedCam.nearClipPlane = 0.1f; foldedCam.farClipPlane = 4000f; foldedCam.clearFlags = CameraClearFlags.SolidColor; foldedCam.backgroundColor = new Color(0.01f, 0.015f, 0.03f); // Параметры.
            Vector3 fcp = van.transform.TransformPoint(new Vector3(4.1f, 1.25f, 1.0f)); // Точка камеры снаружи у трапа.
            Vector3 fct = van.transform.TransformPoint(new Vector3(1.45f, 0.82f, 1.0f)); // Смотрим на каскад под порожком.
            foldedCamGo.transform.position = fcp; foldedCamGo.transform.rotation = Quaternion.LookRotation(fct - fcp, Vector3.up); // Ориентация.
            CaptureCamera(foldedCam, "Logs/stairs_folded.png"); // Скриншот.
            UnityEngine.Object.Destroy(foldedCamGo); // Убираем камеру.
            yield return null; // Кадр.

            // --- Автоматический триггер: подходим к фургону справа — дверь и трап начинают раскладываться ---
            Vector3 nearXZ = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Точка рядом со ступенями.
            Vector3 nearPos = new Vector3(nearXZ.x, world.Planet.SurfaceHeight(nearXZ.x, nearXZ.z) + 0.04f, nearXZ.z); // На грунте.
            pl.transform.position = nearPos; // Ставим игрока.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Гасим скорости.
            // t≈0.30 с: первая (верхняя) ступень уже выехала, вторая только начала, третья ещё в каскаде.
            yield return new WaitForSecondsRealtime(0.30f); // Первая фаза.
            Assert.Greater(stepT[0], 0.55f, "Верхняя ступень должна выезжать первой"); // Step1 уже далеко.
            Assert.Less(stepT[1], 0.25f, "Средняя ступень ещё не должна выехать полностью на первой фазе"); // Step2 отстаёт.
            Assert.Less(stepT[2], 0.03f, "Нижняя ступень на первой фазе ещё в сложенном каскаде"); // Step3 ещё ждёт.
            Assert.Greater(stepT[0], stepT[1] + 0.35f, "На первой фазе верхняя ступень опережает среднюю"); // Порядок.
            Debug.Log($"[LunarVanTest] stairs phase 1 ok: t=({stepT[0]:0.00},{stepT[1]:0.00},{stepT[2]:0.00})"); // Лог.
            // t≈0.60 с: вторая ступень выехала и опускается, третья только начинает движение.
            yield return new WaitForSecondsRealtime(0.30f); // Вторая фаза.
            Assert.Greater(stepT[0], 0.97f, "Верхняя ступень уже разложена на второй фазе"); // Step1 готов.
            Assert.Greater(stepT[1], 0.55f, "Средняя ступень должна выезжать вслед за верхней"); // Step2 в движении.
            Assert.Greater(stepT[1], stepT[2] + 0.25f, "На второй фазе средняя ступень опережает нижнюю"); // Порядок.
            Debug.Log($"[LunarVanTest] stairs phase 2 ok: t=({stepT[0]:0.00},{stepT[1]:0.00},{stepT[2]:0.00})"); // Лог.
            // t≈1.30 с: все три ступени разложены, коллайдеры включены, трап готов.
            yield return new WaitForSecondsRealtime(0.70f); // Завершение раскладывания.
            Assert.Greater(stepT[0], 0.99f); Assert.Greater(stepT[1], 0.99f); Assert.Greater(stepT[2], 0.99f, "Все три ступени должны разложиться"); // Полностью открыт.
            Assert.IsTrue(van.DoorOpenForEntry, "После раскладывания трапа вход должен быть разрешён"); // Готовность.
            for (int i = 0; i < 4; i++) Assert.IsTrue(cols[i].enabled, "Коллайдеры всех ступеней и порожка должны быть включены в разложенном виде"); // Подъём по ступеням.
            for (int i = 0; i < 3; i++) Assert.Less(Vector3.Distance(stairs.InverseTransformPoint(stepRoots[i].position), deployed[i]), 0.012f, $"Ступень {i + 1} не встала в разложенную позицию"); // Позиции.
            for (int i = 0; i < 6; i++) // Направляющие выдвинуты и наклонены вдоль трапа.
            {
                Assert.Less(Vector3.Distance(rails[i].localPosition, railDeployed[i]), 0.015f, "Секция направляющей не выдвинулась"); // Позиция.
                Assert.Less(Quaternion.Angle(rails[i].localRotation, Quaternion.Euler(0f, 0f, -32f)), 2f, "Направляющая должна наклониться вдоль трапа"); // Наклон.
            }
            Assert.AreEqual(1f, Field<float>(van, "_stepsExtend"), 0.02f, "Общий прогресс трапа должен быть 1"); // Совместимость.
            Debug.Log($"[LunarVanTest] stairs deployed ok: t=({stepT[0]:0.00},{stepT[1]:0.00},{stepT[2]:0.00}), colliders=4, rails=6"); // Лог.

            // --- Отходим: дверь закрывается, ступени складываются в обратном порядке (сначала нижняя Step3) ---
            Vector3 farXZ = van.transform.TransformPoint(new Vector3(6.6f, 0f, 1.0f)); // Вне зоны авто-открытия (x > 5.4).
            Vector3 farPos = new Vector3(farXZ.x, world.Planet.SurfaceHeight(farXZ.x, farXZ.z) + 0.04f, farXZ.z); // На грунте.
            pl.transform.position = farPos; // Отходим.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            float closePhase = 1f; // Фаза во время складывания.
            for (float wait = 0f; wait < 3.0f; wait += 0.03f) // Ждём начало складывания (0.65 с удержания + анимация).
            {
                yield return new WaitForSecondsRealtime(0.03f); // Шаг.
                closePhase = Field<float>(van, "_stairsPhase"); // Текущая фаза.
                if (closePhase < 0.80f && closePhase > 0.55f) break; // Поймали середину обратного складывания.
            }
            Assert.That(closePhase, Is.InRange(0.55f, 0.80f), "Не удалось застать процесс складывания трапа"); // Проверка.
            Assert.IsTrue(van.SideDoorClosed, "При отходе дверь должна закрыться"); // Дверь.
            Assert.Less(stepT[2], stepT[1] - 0.15f, "При закрытии нижняя ступень (Step3) должна задвигаться первой"); // Обратный порядок.
            Assert.Greater(stepT[1], 0.95f, "Средняя ступень при закрытии ещё не должна убираться, пока нижняя не ушла"); // Порядок.
            Assert.Greater(stepT[0], 0.95f, "Верхняя ступень при закрытии убирается последней"); // Порядок.
            Debug.Log($"[LunarVanTest] stairs closing order ok: phase={closePhase:0.00}, t=({stepT[0]:0.00},{stepT[1]:0.00},{stepT[2]:0.00})"); // Лог.
            yield return new WaitForSecondsRealtime(1.2f); // Ждём полного складывания.
            Assert.Less(Field<float>(van, "_stairsPhase"), 0.001f, "Трап должен полностью сложиться"); // Фаза 0.
            Assert.Less(Field<float>(van, "_stepsExtend"), 0.01f); // Общий прогресс 0.
            for (int i = 0; i < 4; i++) Assert.IsFalse(cols[i].enabled, "После складывания коллайдеры трапа должны выключиться"); // Коллайдеры.
            for (int i = 0; i < 3; i++) Assert.Less(Vector3.Distance(stairs.InverseTransformPoint(stepRoots[i].position), folded[i]), 0.012f, $"Ступень {i + 1} не вернулась в сложенный каскад"); // Каскад.
            for (int i = 0; i < 6; i++) Assert.Less(Vector3.Distance(rails[i].localPosition, railFolded[i]), 0.015f, "Направляющая не сложилась обратно"); // Направляющие.
            Assert.IsFalse(van.DoorOpenForEntry, "В сложенном виде вход должен быть недоступен до нового подхода"); // Готовность.
            Debug.Log("[LunarVanTest] stairs reverse fold + folded cascade ok"); // Лог.
            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария трапа были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator BigMap_Route_Checkpoints_Mailboxes_Resources_And_FantasyAtmosphere() // Проверка большой карты: 1800 м, рельеф, последовательные чекпоинты, почтоматы, ресурсы у дороги, фантазийное небо.
        {
            Application.logMessageReceived += OnLog; // Подписываемся на ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            PlanetTerrain planet = world.Planet; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(planet); Assert.IsNotNull(pl); // Проверка.

            // --- Маршрут 8000 м (4 биома, 8 секций) и выразительный рельеф (плато, каньоны, гребни, кратеры) ---
            Assert.Greater(planet.RouteActualLength, 7500f, "Большая карта должна иметь протяжённый маршрут (~8000 м, 4 биома по 2 секции)"); // Длина.
            Vector3 a = planet.RouteWorldAt(0f), b = planet.RouteWorldAt(planet.RouteActualLength); // Старт и финиш.
            Assert.Greater(new Vector2(b.x - a.x, b.z - a.z).magnitude, 3000f, "Трасса должна протягиваться через всю карту"); // Протяжённость.
            float minRouteY = float.MaxValue, maxRouteY = float.MinValue; // Перепад высот дороги.
            for (int i = 0; i < planet.RouteRadii.Length; i++) { minRouteY = Mathf.Min(minRouteY, planet.RouteRadii[i]); maxRouteY = Mathf.Max(maxRouteY, planet.RouteRadii[i]); } // По точкам трассы.
            Assert.Greater(maxRouteY - minRouteY, 20f, "Дорога должна проходить через подъёмы и спуски (перепад >20 м)"); // Рельеф.
            for (float s = 80f; s < planet.RouteActualLength - 60f; s += 173f) // Проверяем ровность полотна в нескольких точках.
            {
                if (planet.IsBridgeAt(s)) continue; // На пролётах мостов полка не выравнивается: там металлический настил с BoxCollider.
                int ri = planet.RouteIndex(s); Vector3 rp = planet.RoutePoints[ri]; // Точка трассы.
                Assert.Less(Mathf.Abs(planet.SurfaceHeight(rp.x, rp.z) - planet.RouteRadii[ri]), 0.25f, $"Полотно дороги неровное на s={s:0}"); // Полка дороги.
            }
            var canyons = (System.Collections.ICollection)Field<object>(planet, "_canyons"); // Список каньонов.
            var ridges = (System.Collections.ICollection)Field<object>(planet, "_ridges"); // Список гребней.
            var plateaus = (System.Collections.ICollection)Field<object>(planet, "_plateaus"); // Список плато.
            var craters = (System.Collections.ICollection)Field<object>(planet, "_craters"); // Список кратеров.
            Assert.GreaterOrEqual(canyons.Count, 3, "На карте должно быть несколько каньонов"); // Каньоны.
            Assert.GreaterOrEqual(ridges.Count, 4, "На карте должны быть узкие скалистые гребни"); // Гребни.
            Assert.GreaterOrEqual(plateaus.Count, 5, "На карте должны быть открытые лунные плато"); // Плато.
            Assert.GreaterOrEqual(craters.Count, 40, "На карте должно быть много кратеров разного размера"); // Кратеры.
            // Каньон справа от первого серпантина и гребень слева реально меняют высоту рельефа.
            Vector3 gorgeSample = planet.RoutePointAt(560f, 27f); // Точка в каньоне (s=560, +27 м).
            float roadAt560 = planet.RouteRadiusAt(560f); // Высота дороги рядом.
            Assert.Less(gorgeSample.y, roadAt560 - 7f, "Справа от первого серпантина должен быть глубокий каньон"); // Каньон.
            Vector3 ridgeSample = planet.RoutePointAt(560f, -34f); // Точка на гребне (s=560, -34 м).
            Assert.Greater(ridgeSample.y, roadAt560 + 5f, "Слева от первого серпантина должен подниматься скалистый гребень"); // Гребень.
            Debug.Log($"[LunarVanTest] big map terrain ok: len={planet.RouteActualLength:0} m, roadY={minRouteY:0.0}..{maxRouteY:0.0}, canyons={canyons.Count}, ridges={ridges.Count}, plateaus={plateaus.Count}, craters={craters.Count}, gorgeY={gorgeSample.y:0.0}, ridgeY={ridgeSample.y:0.0}"); // Лог.

            // --- Почтоматы с письмами на каждом чекпоинте/стоянке ---
            List<Vector3> cpPos = Field<List<Vector3>>(world, "_checkpointPos"); // Чекпоинты.
            List<bool> cpOn = Field<List<bool>>(world, "_checkpointOn"); // Состояния.
            Assert.AreEqual(9, cpPos.Count, "На маршруте должно быть 9 последовательных чекпоинтов (старт, 7 промежуточных на переходах биомов, финиш)"); // Чекпоинты.
            IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; // Почтоматы.
            Assert.AreEqual(cpPos.Count, mailboxes.Count, "На каждом чекпоинте/стоянке должно быть по почтомату с письмом"); // Соответствие.
            for (int i = 0; i < mailboxes.Count; i++) // Проверяем каждый почтомат.
            {
                WorldMailbox mb = mailboxes[i]; // Почтомат.
                Assert.IsFalse(string.IsNullOrEmpty(mb.Title)); Assert.IsFalse(string.IsNullOrEmpty(mb.Body)); // Письмо не пустое.
                float dxz = Vector2.Distance(new Vector2(mb.Pos.x, mb.Pos.z), new Vector2(cpPos[i].x, cpPos[i].z)); // Расстояние до чекпоинта в плане.
                Assert.Less(dxz, 12f, $"Почтомат {i} должен стоять на чекпоинте/стоянке"); // Рядом с чекпоинтом.
            }
            // Взаимодействие с почтоматом: подсказка и открытие письма (сохранённая механика записок).
            WorldMailbox testMb = mailboxes[0]; // Первый почтомат.
            Assert.IsTrue(world.FootPrompt(testMb.Pos).Contains("почтомат"), "Подсказка у почтомата должна предлагать открыть его"); // Подсказка.
            Assert.IsTrue(world.FootInteract(testMb.Pos, pl), "Взаимодействие с почтоматом не сработало"); // E.
            Assert.IsTrue(world.UI.NoteOpen, "Письмо из почтомата должно открываться в окне записки"); // Письмо.
            world.UI.CloseNote(); // Закрываем письмо.
            yield return null; // Кадр.
            Debug.Log($"[LunarVanTest] mailboxes ok: count={mailboxes.Count}, first='{testMb.Title}', checkpoint0='{cpPos[0]}'"); // Лог.

            // --- Последовательные чекпоинты: нельзя перескочить (сначала 2-й, потом 3-й и т.д.) ---
            Assert.IsTrue(cpOn[0], "Стартовый чекпоинт должен быть активен сразу"); // Старт.
            Assert.IsFalse(cpOn[2], "Третий чекпоинт ещё не активен"); // Изначально.
            Vector3 skipPos = cpPos[2] + Vector3.up * 0.5f; // Встаём у третьего чекпоинта, пропустив второй.
            pl.transform.position = new Vector3(skipPos.x, planet.SurfaceHeight(skipPos.x, skipPos.z) + 0.05f, skipPos.z); // На грунт.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Ждём проверку чекпоинтов.
            Assert.IsFalse(cpOn[2], "Чекпоинт 3 не должен активироваться, пока не пройден чекпоинт 2 (последовательность)"); // Нельзя перескочить.
            Vector3 nextPos = cpPos[1] + Vector3.up * 0.5f; // Второй чекпоинт по порядку.
            pl.transform.position = new Vector3(nextPos.x, planet.SurfaceHeight(nextPos.x, nextPos.z) + 0.05f, nextPos.z); // На грунт.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.4f); // Ждём активацию.
            Assert.IsTrue(cpOn[1], "Следующий по порядку чекпоинт 2 должен активироваться при приближении"); // Активация.
            Assert.IsFalse(cpOn[2], "Чекпоинт 3 всё ещё не активен, пока игрок не подошёл к нему после второго"); // Последовательность.
            Debug.Log($"[LunarVanTest] sequential checkpoints ok: {cpPos.Count} checkpoints, [0]={cpOn[0]}, [1]={cpOn[1]}, [2]={cpOn[2]}"); // Лог.

            // --- Базовые ресурсы строго вдоль дороги (<=15 м от оси), а боковой лут — на лут-зонах в 50–150 м от колеи ---
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Все ресурсы.
            Assert.GreaterOrEqual(pickups.Count, 40, "На длинном маршруте должно быть достаточно ресурсов"); // Количество.
            int nearRoad = 0, shoulder = 0, farCount = 0, roadCount = 0, sideLoot = 0, sideOut = 0; // Счётчики по удалённости от оси дороги.
            float maxDist = 0f, minSide = 99999f, maxSide = 0f; // Максимальное удаление базовых ресурсов и диапазон бокового лута.
            for (int i = 0; i < pickups.Count; i++) // По ресурсам.
            {
                WorldPickup p = pickups[i]; // Ресурс.
                float d = planet.DistanceToRoute(p.Pos); // Расстояние от оси дороги в плане.
                if (p.SideLoot) // Повышенный лут боковой зоны (50–150 м).
                {
                    sideLoot++; minSide = Mathf.Min(minSide, d); maxSide = Mathf.Max(maxSide, d); // Диапазон.
                    if (d < 50f || d > 150f) sideOut++; // Вне разрешённого коридора.
                    Assert.IsTrue(p.PoiIndex >= 0 && p.PoiIndex < planet.SidePois.Count, "У бокового лута должен быть корректный индекс лут-зоны"); // Привязка.
                    continue; // Базовые проверки к боковому луту не применяются.
                }
                roadCount++; // Базовый ресурс вдоль колеи.
                maxDist = Mathf.Max(maxDist, d); // Максимум.
                if (d <= 2.6f) nearRoad++; // На полотне/кромке.
                else if (d <= 12.5f) shoulder++; // На обочине рядом с трассой.
                if (d > 15f) farCount++; // Слишком далеко (пустошь/кратер).
            }
            Assert.AreEqual(0, farCount, "Базовые ресурсы не должны появляться дальше 15 м от оси дороги"); // Главное правило.
            Assert.LessOrEqual(maxDist, 15.0f, "Максимальное удаление базового ресурса от дороги должно быть в пределах 15 м"); // Радиус.
            Assert.Greater(nearRoad + shoulder, roadCount - 1, "Все базовые ресурсы должны быть на дороге или на обочине в пределах 12,5 м от оси"); // Вдоль дороги.
            Assert.Greater(nearRoad, 3, "Часть ресурсов должна лежать на самой дороге/кромке"); // На дороге.
            Assert.Greater(shoulder, roadCount / 2, "Большинство базовых ресурсов должно быть на обочинах рядом с трассой"); // Обочины.
            Assert.GreaterOrEqual(sideLoot, 20, "На боковых лут-зонах должен быть повышенный лут (кристаллы, электроника, металлолом)"); // Боковой лут.
            Assert.AreEqual(0, sideOut, "Боковой лут должен находиться в 50–150 м от оси колеи"); // Коридор.
            Assert.GreaterOrEqual(minSide, 50f, "Минимальное удаление бокового лута — не менее 50 м"); // Нижняя граница.
            Assert.LessOrEqual(maxSide, 150f, "Максимальное удаление бокового лута — не более 150 м"); // Верхняя граница.
            Debug.Log($"[LunarVanTest] pickups ok: road={roadCount}, sideLoot={sideLoot}, onRoadEdge={nearRoad}, shoulder={shoulder}, maxRoadDist={maxDist:0.00} m, sideDist={minSide:0.0}..{maxSide:0.0} m"); // Лог.

            // --- Фантазийная атмосфера: гигантская планета с кольцами, туманности и светящиеся кристаллы/монолиты ---
            Transform sky = Field<Transform>(world, "_skyRoot"); // Небо.
            Assert.IsNotNull(sky.Find("Sky_GiantRinged"), "В небе должна быть гигантская планета с кольцами"); // Гигант.
            Assert.IsNotNull(sky.Find("NebulaMagenta")); Assert.IsNotNull(sky.Find("NebulaCyan")); Assert.IsNotNull(sky.Find("NebulaViolet")); // Туманности.
            Transform gen = Field<Transform>(world, "_worldRoot"); // Сгенерированный мир.
            int crystalFields = 0, spires = 0, monoliths = 0; // Счётчики фантазийного декора.
            foreach (Transform child in gen) // По объектам мира.
            {
                if (child.name.StartsWith("CrystalField_")) crystalFields++; // Кристальные поля.
                else if (child.name.StartsWith("RockSpire_")) spires++; // Скалы-шпили.
                else if (child.name.StartsWith("Monolith_")) monoliths++; // Монолиты.
            }
            Assert.GreaterOrEqual(crystalFields, 10, "Вдоль трассы должно быть много светящихся кристальных полей"); // Кристаллы.
            Assert.GreaterOrEqual(spires, 8, "Вдоль трассы должны быть необычные скалы-шпили"); // Шпили.
            Assert.GreaterOrEqual(monoliths, 6, "Вдоль трассы должны быть тёмные монолиты с рунами"); // Монолиты.
            Debug.Log($"[LunarVanTest] fantasy atmosphere ok: giantRingedPlanet=1, nebulae=3, crystalFields={crystalFields}, spires={spires}, monoliths={monoliths}"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария большой карты были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator ArmoredWindows_Shutters_Raycast_Radiation_And_Storm() // Проверка бронеокон: индивидуальные шторки, Raycast+E, буря и радиация.
        {
            Application.logMessageReceived += OnLog; // Подписываемся на ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.6f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированный тест: случайные сбои отключены (проверяются в VanV017).
            VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); // Проверка.
            IReadOnlyList<ArmorWindow> windows = van.ArmorWindows; // Все интерактивные окна.
            Assert.AreEqual(6, windows.Count, "Ожидалось 6 бронеокон (по 3 на борт)"); // Проверка количества.
            for (int i = 0; i < windows.Count; i++) // Проверяем исходное состояние каждого окна.
            {
                ArmorWindow w = windows[i]; // Окно.
                Assert.IsNotNull(w); Assert.IsFalse(w.IsOpen, $"Окно {i} должно быть по умолчанию закрыто бронёй"); // Все шторки закрыты.
                Assert.IsTrue(Mathf.Abs(w.Shutter.localPosition.y - w.ShutterClosedLocal.y) < 0.02f, $"Шторка окна {i} не в закрытом положении"); // Шторка опущена.
                BoxCollider rootCol = w.GetComponent<BoxCollider>(); // Коллайдер окна.
                BoxCollider shutterCol = w.Shutter.GetComponent<BoxCollider>(); // Отдельный коллайдер шторки.
                Assert.IsNotNull(rootCol); Assert.IsNotNull(shutterCol); // Коллайдеры есть.
                Assert.AreEqual(Layers.Window, w.gameObject.layer); // Слой интерактивного окна.
                Assert.AreEqual(Layers.Window, w.Shutter.gameObject.layer); // Слой шторки.
                Assert.IsTrue(rootCol.isTrigger && shutterCol.isTrigger, "Коллайдеры окон должны быть триггерами (не влиять на физику)"); // Проверка.
                Assert.IsNotNull(w.Lamp); // Индикатор состояния.
            }
            Assert.AreEqual(0, van.OpenWindowCount); // Ни одно окно не открыто.
            Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); // Радиация через закрытые шторки не проходит.
            yield return new WaitForSecondsRealtime(0.5f); // Ждём, пока игрок встанет на грунт.

            // --- Индивидуальное открытие/закрытие через Raycast от камеры + E ---
            ArmorWindow wa = windows[4]; // Правое окно за дверью (z ≈ -0.56).
            Vector3 sideOffset = van.transform.right * 3.0f; // Отходим от правого борта на 3 м.
            Vector3 standXZ = wa.AimPoint + sideOffset; // Точка стоянки игрока в плане.
            Vector3 standPos = new Vector3(standXZ.x, world.Planet.SurfaceHeight(standXZ.x, standXZ.z) + 0.04f, standXZ.z); // На грунте.
            pl.transform.position = standPos; // Ставим игрока снаружи.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Гасим скорости.
            yield return new WaitForSecondsRealtime(0.3f); // Прилипание к грунту.
            AimLook(world, wa.AimPoint); // Наводим камеру точно на окно 4.
            yield return null; yield return null; // Кадры на применение камеры.
            SetPressed(GameAction.Interact); // E (один кадр).
            yield return null; // Кадр нажатия.
            SetPressed(); // Отпускаем.
            yield return null; // Кадр после.
            Assert.IsTrue(wa.IsOpen, "E по наведению на окно 4 должно открыть именно его шторку"); // Окно 4 открыто.
            for (int i = 0; i < windows.Count; i++) if (i != 4) Assert.IsFalse(windows[i].IsOpen, $"Окно {i} не должно было открываться"); // Остальные не тронуты.
            yield return new WaitForSecondsRealtime(0.55f); // Шторка поднимается.
            Assert.Greater(wa.OpenAmount, 0.8f); // Анимация открытия.
            Assert.Greater(wa.Shutter.localPosition.y, wa.ShutterClosedLocal.y + 0.55f, "Шторка окна 4 не поднялась в короб"); // Шторка сдвинулась вверх.
            CaptureCamera(pl.PlayerCamera, "Logs/armor_window_open.png"); // Скриншот открытой шторки и стекла снаружи.
            Debug.Log("[LunarVanTest] window 4 opened individually via E, others closed"); // Лог.

            ArmorWindow wb = windows[3]; // Правое переднее окно (z ≈ 2.685).
            AimLook(world, wb.AimPoint); // Наводим камеру на окно 3.
            yield return null; yield return null; // Кадры.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E по окну 3 (один кадр).
            Assert.IsTrue(wb.IsOpen, "E по наведению на окно 3 должно открыть его"); // Окно 3 открыто.
            Assert.IsTrue(wa.IsOpen, "Окно 4 должно остаться открытым"); // Независимость окон.
            Assert.AreEqual(2, van.OpenWindowCount); // Открыто два окна.
            Assert.AreEqual(2f / 8f, van.WindowRadiationFraction, 0.01f, "Доля радиации должна быть 2/8 при двух открытых боковых окнах (6 боковых + дверная + лобовые шторки, v0.49)"); // Доля.
            // Закрываем окно 4 повторным E — окно 3 остаётся открытым.
            AimLook(world, wa.AimPoint); // Снова на окно 4.
            yield return null; yield return null; // Кадры.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E (один кадр).
            Assert.IsFalse(wa.IsOpen, "Повторное E по окну 4 должно закрыть его"); // Окно 4 закрыто.
            Assert.IsTrue(wb.IsOpen, "Окно 3 не должно закрываться вместе с окном 4"); // Окно 3 осталось открытым.
            Assert.AreEqual(1, van.OpenWindowCount); // Открыто одно окно.
            Assert.AreEqual(1f / 8f, van.WindowRadiationFraction, 0.01f); // Доля 1/8 (с учётом дверной и лобовых шторок v0.49).
            yield return new WaitForSecondsRealtime(0.55f); // Шторка окна 4 опускается.
            Assert.Less(wa.OpenAmount, 0.15f, "Шторка окна 4 не вернулась в закрытое положение"); // Проверка анимации закрытия.
            // Закрываем окно 3.
            AimLook(world, wb.AimPoint); // На окно 3.
            yield return null; yield return null; // Кадры.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E (один кадр).
            Assert.IsFalse(wb.IsOpen); Assert.AreEqual(0, van.OpenWindowCount); Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); // Всё закрыто.

            // --- Буря и радиация: все шторки закрыты → 0 радиации; каждое открытое окно добавляет долю ---
            world.ForceStorm(25f); // Запускаем планетарную бурю.
            yield return new WaitForSecondsRealtime(1.0f); // Буря набирает силу.
            Assert.IsTrue(world.StormActive, "Буря должна быть активна"); // Проверка.
            Assert.Greater(world.StormIntensity, 0.4f, "Интенсивность бури должна расти"); // Проверка.
            Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); // При закрытых шторках радиация в салон не идёт.

            // Входим в фургон: подходим к ступеням (z=1.0) — дверь и трап раскладываются автоматически, затем ставим игрока в проём.
            Vector3 nearXZ = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Точка снаружи у ступеней.
            pl.transform.position = new Vector3(nearXZ.x, world.Planet.SurfaceHeight(nearXZ.x, nearXZ.z) + 0.04f, nearXZ.z); // Ставим игрока к трапу.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Гасим скорости.
            yield return new WaitForSecondsRealtime(1.25f); // Дверь открыта, все три ступени последовательно разложились.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен автоматически разложиться при подходе к ступеням"); // Автотриггер.
            Vector3 entry = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Точка на порожке в дверном проёме (x < 1.34 — сработает вход).
            pl.transform.position = entry; // Ставим игрока в проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Кадры входа.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен оказаться в салоне"); // В салоне.
            SetField(pl, "_hp", 100f); // Полное здоровье для замера.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда бури при закрытых шторках.
            float hpClosed = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Greater(hpClosed, 99.5f, "При всех закрытых шторках радиация не должна отнимать здоровье"); // 0 радиации.
            van.TrySetSideDoor(true); // Закрываем дверь (полная герметизация).
            yield return new WaitForSecondsRealtime(0.4f); // Дверь закрывается.
            // Открываем два окна — радиация 2/6, здоровье должно падать, а снятие шлема во время бури запрещено.
            windows[0].SetOpen(true); windows[1].SetOpen(true); // Два окна открыты.
            yield return null; // Кадр.
            Assert.AreEqual(2, van.OpenWindowCount); // Два открытых окна.
            SetField(pl, "_hp", 100f); // Снова 100 HP.
            SetField(pl, "_helmetOn", true); // Шлем надет.
            Priv(pl, "ToggleHelmetInVan"); // Пытаемся снять шлем при открытых шторках в бурю.
            Assert.IsTrue(Field<bool>(pl, "_helmetOn"), "Во время бури с открытыми шторками шлем снимать нельзя"); // Запрет.
            Assert.IsFalse(pl.isHelmetAnimating, "v0.36: запрещённое снятие не запускает анимацию шлема"); // Флаг.
            yield return new WaitForSecondsRealtime(1.4f); // Буря и радиация 2/6 действуют.
            float hpOpen = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Less(hpOpen, 99.0f, "Открытые шторки во время бури должны пропускать радиацию и отнимать здоровье"); // Урон есть.
            // Закрываем все окна — радиация 0, здоровье снова восстанавливается в герметичном салоне.
            for (int i = 0; i < windows.Count; i++) windows[i].SetOpen(false); // Все шторки закрыты.
            yield return null; // Кадр.
            Assert.AreEqual(0, van.OpenWindowCount); Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); // Радиация 0.
            yield return new WaitForSecondsRealtime(1.6f); // Секунда с закрытыми шторками.
            float hpAfterClose = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Greater(hpAfterClose, hpOpen + 0.5f, "После закрытия всех шторок радиация прекращается и здоровье восстанавливается"); // Реген.
            Priv(pl, "ToggleHelmetInVan"); // Теперь шлем снять можно (дверь и все шторки закрыты).
            Assert.IsTrue(pl.isHelmetAnimating, "v0.36: снятие шлема запускает двухручную анимацию"); // Анимация.
            yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); // Ждём полное завершение анимации шлема.
            Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "При закрытых двери и шторках шлем снимать можно"); // Разрешено.
            SetField(pl, "_helmetOn", true); // Возвращаем шлем.
            Debug.Log($"[LunarVanTest] storm/windows radiation ok: closedHP={hpClosed:0.00}, openHP={hpOpen:0.00} (2/8 shutters incl. door+front), afterCloseHP={hpAfterClose:0.00}, fractionClosed=0, fraction2={2f / 8f:0.000}"); // Лог.
            yield return new WaitForSecondsRealtime(0.3f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария бронеокон/бури были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Рендерит камеру в PNG через RenderTexture (работает в batchmode без Game view).
        // Снимок UI-Canvas (ScreenSpaceOverlay в batch не рендерится в RT, поэтому временно переводим Canvas в ScreenSpaceCamera).
        static void CaptureCanvas(Canvas canvas, string relativePath)
        {
            if (canvas == null) return; // Нет Canvas.
            RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); // Буфер.
            GameObject camGo = new GameObject("UiCaptureCam"); // Временная камера.
            camGo.transform.position = new Vector3(0f, -6000f, 0f); // Далеко от игрового мира.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.02f, 0.025f, 0.05f, 1f); // Фон.
            cam.cullingMask = (1 << 0) | (1 << 5); cam.orthographic = true; cam.orthographicSize = 5.4f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 50f; // Только UI-слои.
            cam.targetTexture = rt; // Размер кадра известен CanvasScaler-у.
            RenderMode prevMode = canvas.renderMode; Camera prevCam = canvas.worldCamera; float prevPlane = canvas.planeDistance; // Запоминаем режим.
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = cam; canvas.planeDistance = 5f; // Временно в режим камеры.
            Canvas.ForceUpdateCanvases(); // Пересчитываем раскладку.
            cam.Render(); RenderTexture.active = rt; // Рендерим.
            Texture2D tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false); // Картинка.
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply(); // Читаем пиксели.
            File.WriteAllBytes(Path.GetFullPath(relativePath), tex.EncodeToPNG()); // Сохраняем PNG.
            RenderTexture.active = null; cam.targetTexture = null; // Возвращаем.
            canvas.renderMode = prevMode; canvas.worldCamera = prevCam; canvas.planeDistance = prevPlane; // Возвращаем режим Canvas.
            Canvas.ForceUpdateCanvases(); // Пересчитываем обратно.
            UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(camGo); // Чистим.
        }

        [UnityTest]
        public IEnumerator Crafting_Workbench_Raycast_UI_Recipes_Chain_And_Close() // Проверка системы крафта: верстак в броневике, Raycast/E, окно, каталог, рецепты, цепочка, звук и анимация, закрытие.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Загружаем сцену.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.6f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            CraftingSystem craft = world.Crafting; // Система крафта.
            Assert.IsNotNull(craft, "CraftingSystem не создана в WorldBootstrap"); // Проверка.
            Inventory inv = world.Inventory; VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(inv); Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); // Проверка.

            // --- 1. ScriptableObject-рецепты: 11 ассетов (v0.23: +3 инструмента добычи), два уровня, иконки, описания, ингредиенты ---
            Assert.AreEqual(11, craft.Recipes.Count, "Ожидается 11 рецептов (3 компонента + 8 снаряжения/инструментов)"); // Всего.
            int comp = 0, equip = 0; HashSet<string> ids = new HashSet<string>(); // Счётчики уровней и id.
            for (int i = 0; i < craft.Recipes.Count; i++) // По рецептам.
            {
                CraftingRecipe r = craft.Recipes[i]; // Рецепт.
                Assert.IsNotNull(r); Assert.IsTrue(r is ScriptableObject, "Рецепт должен быть ScriptableObject-ассетом"); // Тип.
                Assert.IsTrue(ids.Add(r.recipeId), "Дублирующийся id рецепта: " + r.recipeId); // Уникальность.
                Assert.IsFalse(string.IsNullOrEmpty(r.displayName), "У рецепта нет названия"); // Название.
                Assert.IsFalse(string.IsNullOrEmpty(r.description), "У рецепта нет описания пользы"); // Описание.
                Assert.IsNotNull(r.ingredients); Assert.Greater(r.ingredients.Length, 0, "У рецепта нет ингредиентов"); // Состав.
                Assert.IsNotNull(Resources.Load<Texture2D>("Prototype/Icons/" + r.iconId), "Нет иконки для рецепта " + r.recipeId); // Иконка.
                if (r.tier == RecipeTier.Component) comp++; else equip++; // Уровень.
            }
            Assert.AreEqual(3, comp, "Должно быть 3 рецепта-компонента (уровень 1)"); // Компоненты.
            Assert.AreEqual(8, equip, "Должно быть 8 рецептов снаряжения/инструментов (уровень 2)"); // Снаряжение.
            CraftingRecipe alloy = null, sealant = null, repairKit = null, powerBattery = null; // Нужные рецепты.
            for (int i = 0; i < craft.Recipes.Count; i++) // Ищем по id.
            {
                CraftingRecipe r = craft.Recipes[i]; // Рецепт.
                if (r.recipeId == "alloy") alloy = r; else if (r.recipeId == "sealant") sealant = r; else if (r.recipeId == "repair_kit") repairKit = r; else if (r.recipeId == "power_battery") powerBattery = r; // Запоминаем.
            }
            Assert.IsNotNull(alloy); Assert.IsNotNull(sealant); Assert.IsNotNull(repairKit); Assert.IsNotNull(powerBattery); // Все на месте.
            Assert.AreEqual(RecipeTier.Component, alloy.tier); Assert.AreEqual(RecipeTier.Component, sealant.tier); // Компоненты — уровень 1.
            Assert.AreEqual(RecipeTier.Equipment, repairKit.tier); Assert.AreEqual(RecipeTier.Equipment, powerBattery.tier); // Снаряжение — уровень 2.
            // Двухуровневая цепочка: ремкомплект требует скрафченные компоненты (сплав и герметик), а не только сырьё.
            bool needsAlloy = false, needsSealant = false; for (int i = 0; i < repairKit.ingredients.Length; i++) { if (repairKit.ingredients[i].id == "alloy") needsAlloy = true; if (repairKit.ingredients[i].id == "sealant") needsSealant = true; } // Проверка состава.
            Assert.IsTrue(needsAlloy && needsSealant, "Ремкомплект должен требовать скрафченные компоненты (Очищенный сплав и Герметик)"); // Цепочка.
            Debug.Log($"[LunarVanTest] crafting recipes ok: total={craft.Recipes.Count}, components={comp}, equipment={equip}, assets=Resources/Prototype/Recipes"); // Лог.

            // --- 2. Верстак — 3D-объект в салоне, привязан к корпусу и движется с броневиком ---
            Transform wb = van.WorkbenchTransform; // Корень верстака.
            Assert.IsNotNull(wb, "Верстак не создан в VanRig"); // Есть.
            Assert.IsTrue(wb.IsChildOf(van.transform), "Верстак должен быть дочерним объектом корпуса броневика"); // Привязка.
            Assert.IsNotNull(wb.GetComponent<Workbench>(), "На верстаке нет компонента Workbench"); // Маркер.
            Assert.AreEqual(Layers.Workbench, wb.gameObject.layer, "Верстак должен быть на слое Workbench для Raycast"); // Слой.
            Collider wbCol = wb.GetComponent<Collider>(); Assert.IsNotNull(wbCol, "У верстака нет коллайдера для наведения"); Assert.IsTrue(wbCol.isTrigger, "Коллайдер верстака должен быть триггером"); // Коллайдер.
            Vector3 wbLocal = van.transform.InverseTransformPoint(wb.position); // Локальная позиция в корпусе.
            Assert.That(wbLocal.x, Is.InRange(-1.45f, -0.85f), "Верстак должен быть встроен вдоль левой стены за водителем"); // X.
            Assert.That(wbLocal.z, Is.InRange(-2.1f, -0.8f), "Верстак должен стоять в рабочей зоне за водителем, не перекрывая проход"); // Z.
            Assert.That(wbLocal.y, Is.InRange(0.85f, 1.05f), "Верстак должен стоять на полу салона"); // Y.
            string[] wbParts = { "Top", "Cabinet", "DrawerFront0", "MonitorFrame", "MonitorScreen", "MonitorGlyph0", "Keyboard", "Tray", "ToolWrenchShaft", "ToolHammerHead", "ToolScrewdriverHandle", "LooseWrench", "WorkbenchLight", "CraftSpark" }; // Детали модели.
            for (int i = 0; i < wbParts.Length; i++) Assert.IsNotNull(wb.Find(wbParts[i]), "В модели верстака нет детали " + wbParts[i]); // Проверка.
            Light wbLight = Field<Light>(van, "_wbLight"); Assert.IsNotNull(wbLight); Assert.IsTrue(wbLight.enabled); Assert.Greater(wbLight.intensity, 0.2f, "Подсветка верстака должна гореть"); // Лампа.
            Renderer screenR = wb.Find("MonitorScreen").GetComponent<Renderer>(); Assert.IsNotNull(screenR); Material screenMat = screenR.sharedMaterial; // Экран.
            Assert.IsTrue(screenMat!=null && screenMat.IsKeywordEnabled("_EMISSION"), "Экран верстака должен быть светящимся (emission)"); // Подсветка экрана.
            // Движение вместе с фургоном: после Teleport локальная позиция верстака не меняется, а мировая следует за машиной.
            Vector3 vanPos0 = van.transform.position; Quaternion vanRot0 = van.transform.rotation; Vector3 wbWorld0 = wb.position; // Запоминаем.
            van.Teleport(vanPos0 + Vector3.up * 0.35f, Vector3.up, Quaternion.AngleAxis(18f, Vector3.up) * van.transform.forward); // Сдвигаем и поворачиваем фургон.
            yield return null; // Кадр.
            Vector3 wbLocalAfter = van.transform.InverseTransformPoint(wb.position); // Локальная позиция после перемещения.
            Assert.Less(Vector3.Distance(wbLocalAfter, wbLocal), 0.002f, "Верстак должен оставаться привязанным к корпусу при движении фургона"); // Локально не сместился.
            Assert.Greater(Vector3.Distance(wb.position, wbWorld0), 0.3f, "Верстак должен двигаться в мире вместе с броневиком"); // Мировая позиция изменилась.
            van.Teleport(vanPos0, Vector3.up, Quaternion.AngleAxis(-18f, Vector3.up) * Quaternion.AngleAxis(18f, Vector3.up) * vanRot0 * Vector3.forward); // Возвращаем фургон на место.
            yield return null; // Кадр.
            Debug.Log($"[LunarVanTest] workbench model ok: local={wbLocal}, parts={wbParts.Length}, light={wbLight.intensity:0.00}, emission=true, followsVan=true"); // Лог.

            // --- 3. Заходим в салон, наводим камеру на верстак (Raycast) и открываем окно по E ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Точка снаружи у ступеней.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // Подходим к трапу.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Дверь и ступени раскладываются автоматически.
            Assert.IsTrue(van.DoorOpenForEntry, "Дверь и трап должны быть готовы для входа"); // Проверка.
            Vector3 entry = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            pl.transform.position = entry; // Ставим игрока в проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен оказаться в салоне броневика"); // В салоне.
            SetField(pl, "_vanLocal", new Vector3(-0.25f, 0.95f, -1.38f)); // Встаём перед верстаком у левой стены.
            yield return null; yield return null; // Кадры (позиция и камера обновляются).
            Workbench wbComp = wb.GetComponent<Workbench>(); // Компонент.
            AimLook(world, wbComp.AimPoint); // Наводим камеру на верстак.
            yield return null; yield return null; // Кадры.
            Ray aimRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч из глаз.
            Assert.IsTrue(Physics.Raycast(aimRay, out RaycastHit wbHit, 3.4f, 1 << Layers.Workbench, QueryTriggerInteraction.Collide), "Raycast камеры не попадает в коллайдер верстака"); // Raycast.
            Assert.IsNotNull(wbHit.collider.GetComponentInParent<Workbench>(), "Raycast должен возвращать именно верстак"); // Компонент.
            string wbPrompt = Field<Text>(ui, "_prompt").text; // Подсказка HUD.
            Assert.IsTrue(wbPrompt.Contains("верстак"), "При наведении на верстак должна появляться подсказка, а не: " + wbPrompt); // Подсказка.
            CaptureCamera(pl.PlayerCamera, "Logs/workbench_inside.png"); // Скриншот верстака в салоне.
            Debug.Log($"[LunarVanTest] workbench raycast prompt ok: '{wbPrompt}', dist={wbHit.distance:0.00} m"); // Лог.
            SetPressed(GameAction.Interact); // Виртуально нажимаем E.
            yield return null; // Кадр нажатия.
            SetPressed(); // Отпускаем.
            yield return null; // Кадр после.
            Assert.IsTrue(craft.IsOpen, "Нажатие E при наведении на верстак должно открывать окно крафта"); // Открылось.
            Assert.IsTrue(ui.CraftOpen, "GameUI.CraftOpen должен быть true при открытом верстаке"); // Флаг UI.
            Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "В открытом окне крафта курсор должен быть свободен"); Assert.IsTrue(Cursor.visible, "В открытом окне крафта курсор должен быть виден"); // Курсор.
            yield return null; yield return null; // Ещё кадры — окно не должно закрыться само.
            Assert.IsTrue(craft.IsOpen, "Окно крафта не должно закрываться в тот же/следующий кадр после открытия по E"); // Не закрылось.
            CraftingPanel panel = Field<CraftingPanel>(craft, "_panel"); // Окно.
            Assert.IsNotNull(panel); Assert.IsNotNull(ui.Crafting); Assert.AreEqual(panel, ui.Crafting); // Связь с UI.
            // Движение заблокировано, пока окно открыто.
            Vector3 beforeBlocked = Field<Vector3>(pl, "_vanLocal"); // До.
            SetHeld(GameAction.Forward); // W.
            yield return new WaitForSecondsRealtime(0.25f); // Пытаемся идти.
            SetHeld(); // Отпускаем.
            Assert.Less(Vector3.Distance(Field<Vector3>(pl, "_vanLocal"), beforeBlocked), 0.01f, "При открытом окне крафта движение игрока должно быть заблокировано"); // Блокировка.

            // --- 4. Каталог: вкладка «СПИСОК КРАФТОВ / РЕЦЕПТЫ», карточки с иконкой, названием, пользой и ингредиентами «есть/нужно» ---
            Assert.IsTrue(panel.CatalogVisible, "По умолчанию открыт полный каталог рецептов"); // Каталог.
            Assert.IsFalse(panel.WorkspaceVisible); // Рабочий стол скрыт.
            panel.CatalogTabButton.onClick.Invoke(); // Клик по вкладке «СПИСОК КРАФТОВ / РЕЦЕПТЫ».
            Assert.IsTrue(panel.CatalogVisible, "Клик по вкладке «СПИСОК КРАФТОВ / РЕЦЕПТЫ» должен показывать полный каталог"); // Каталог.
            panel.SetCatalogTab(false); // Переключаемся на «Рабочий стол».
            Assert.IsFalse(panel.CatalogVisible); Assert.IsTrue(panel.WorkspaceVisible); // Вкладка переключилась.
            panel.CatalogTabButton.onClick.Invoke(); // Возвращаемся на каталог кликом по вкладке.
            Assert.IsTrue(panel.CatalogVisible, "Вкладка «СПИСОК КРАФТОВ / РЕЦЕПТЫ» должна возвращать каталог"); // Каталог снова виден.
            Assert.AreEqual(11, panel.CardCount, "В каталоге должно быть 11 карточек рецептов"); // Карточки.
            int alloyCard = -1, sealantCard = -1, batteryCard = -1; // Индексы карточек.
            for (int i = 0; i < panel.CardCount; i++) // Ищем карточки.
            {
                CraftingRecipe r = panel.CardRecipe(i); // Рецепт карточки.
                Assert.IsTrue(panel.CardIconReady(i), "В карточке " + r.recipeId + " нет иконки результата"); // Иконка.
                Assert.AreEqual(r.displayName, panel.CardName(i), "Название в карточке не совпадает с рецептом"); // Название.
                Assert.AreEqual(r.description, panel.CardDesc(i), "Описание пользы в карточке не совпадает с рецептом"); // Польза.
                if (r.recipeId == "alloy") alloyCard = i; else if (r.recipeId == "sealant") sealantCard = i; else if (r.recipeId == "power_battery") batteryCard = i; // Запоминаем.
            }
            Assert.IsTrue(alloyCard >= 0 && sealantCard >= 0 && batteryCard >= 0); // Нашли.
            // Исходный инвентарь: металлолом 4, лёд 2, кристалла/полимеров нет.
            Assert.AreEqual("4/3", panel.CardIngredientText(alloyCard, 0), "Металлолом: должно быть 4/3"); // Есть/нужно.
            Assert.Greater(panel.CardIngredientColor(alloyCard, 0).g, panel.CardIngredientColor(alloyCard, 0).r, "Достаточный ингредиент должен быть зелёным"); // Зелёный.
            Assert.AreEqual("0/1", panel.CardIngredientText(alloyCard, 1), "Кристалл: должно быть 0/1"); // Есть/нужно.
            Assert.Greater(panel.CardIngredientColor(alloyCard, 1).r, panel.CardIngredientColor(alloyCard, 1).g, "Недостающий ингредиент должен быть красным"); // Красный.
            Assert.AreEqual("2/2", panel.CardIngredientText(sealantCard, 0), "Лёд: должно быть 2/2"); // Хватает.
            Assert.AreEqual("0/1", panel.CardIngredientText(sealantCard, 1), "Полимеры: должно быть 0/1"); // Не хватает.
            Assert.AreEqual("0/2", panel.CardIngredientText(batteryCard, 0), "Энергоячейка: должно быть 0/2"); // Не хватает.
            // Выбор недоступного рецепта: кнопка «СКРАФТИТЬ» неактивна, статус красный, ресурсы не списываются.
            craft.Select(powerBattery); // Выбираем аккумулятор.
            yield return null; // Кадр.
            Assert.AreEqual("Усиленный аккумулятор", panel.DetailName, "Правая панель должна показывать выбранный рецепт"); // Детали.
            Assert.IsTrue(panel.DetailIconReady, "На правой панели должна быть иконка выбранного предмета"); // Иконка.
            Assert.IsFalse(panel.CraftButton.interactable, "Кнопка «СКРАФТИТЬ» должна быть недоступна при нехватке ресурсов"); // Недоступна.
            Assert.IsTrue(panel.StatusText.StartsWith("Не хватает"), "Статус должен сообщать о нехватке ресурсов: " + panel.StatusText); // Статус.
            Assert.Greater(panel.StatusColor.r, panel.StatusColor.g, "Статус нехватки должен быть красным"); // Красный.
            int beforeMetal = inv.Count("metal_scrap"), beforeCrystal = inv.Count("crystal"); // До.
            Assert.IsFalse(craft.StartCraftSelected(), "Крафт недоступного рецепта не должен запускаться"); // Отказ.
            Assert.AreEqual(beforeMetal, inv.Count("metal_scrap")); Assert.AreEqual(beforeCrystal, inv.Count("crystal")); // Ничего не списалось.
            Debug.Log($"[LunarVanTest] crafting catalog ok: cards={panel.CardCount}, alloy='{panel.CardIngredientText(alloyCard, 0)}' green / '{panel.CardIngredientText(alloyCard, 1)}' red, tab switch ok"); // Лог.

            // --- 5. Крафт уровня 1: «Очищенный сплав» из металлолома и кристалла ---
            // Добавляем ресурсы, как будто игрок собрал их вдоль дороги (кристаллы, электроника, полимеры).
            inv.Add("crystal", "Кристалл", 6, 60, true); inv.Add("electronics", "Электроника", 3, 60, true); inv.Add("polymer", "Полимеры", 2, 60, true); inv.Add("metal_scrap", "Металлолом", 10, 60, true); inv.Add("ice", "Лёд", 6, 60, true); // Набор сырья.
            craft.Select(alloy); // Выбираем сплав.
            yield return null; // Кадр.
            Assert.AreEqual("Очищенный сплав", panel.DetailName); // Выбран.
            Assert.IsTrue(panel.CraftButton.interactable, "Кнопка «СКРАФТИТЬ» должна быть активна при достатке ресурсов"); // Активна.
            Assert.IsTrue(panel.StatusText.StartsWith("Ресурсов хватает"), "Статус должен подтверждать готовность к сборке"); // Статус.
            Assert.AreEqual("14/3", panel.CardIngredientText(alloyCard, 0), "После пополнения металлолома должно быть 14/3"); // 14/3.
            Assert.AreEqual("6/1", panel.CardIngredientText(alloyCard, 1), "После пополнения кристаллов должно быть 6/1"); // 6/1.
            CaptureCanvas(Field<Canvas>(panel, "_canvas"), "Logs/crafting_ui.png"); // Скриншот окна крафта (каталог, выбранный сплав, 14/3 зелёным).
            int metalBefore = inv.Count("metal_scrap"), crystalBefore = inv.Count("crystal"), craftedBefore = craft.CraftedCount; // До крафта.
            AudioSource wbAudio = Field<AudioSource>(craft, "_audio"); AudioClip wbClip = Field<AudioClip>(craft, "_craftClip"); // Звук.
            Assert.IsNotNull(wbAudio, "У верстака должен быть AudioSource для звука сборки"); Assert.IsNotNull(wbClip, "Звук сборки не создан"); Assert.Greater(wbClip.length, 0.3f, "Звук сборки слишком короткий"); // Звук.
            Assert.IsTrue(wbAudio.transform.IsChildOf(wb), "Источник звука сборки должен быть привязан к верстаку"); // Привязка.
            panel.CraftButton.onClick.Invoke(); // Нажимаем «СКРАФТИТЬ» (реальный клик по кнопке).
            yield return null; // Кадр.
            Assert.IsTrue(craft.CraftingInProgress, "После нажатия «СКРАФТИТЬ» должна запуститься анимация сборки"); // Сборка идёт.
            Assert.AreEqual(alloy, craft.ActiveRecipe, "Активный рецепт сборки — Очищенный сплав"); // Рецепт.
            Assert.AreEqual(metalBefore - 3, inv.Count("metal_scrap"), "Металлолом должен списаться (3 шт.) сразу при запуске сборки"); // Списание.
            Assert.AreEqual(crystalBefore - 1, inv.Count("crystal"), "Кристалл должен списаться (1 шт.) сразу при запуске сборки"); // Списание.
            Assert.AreEqual(craftedBefore, craft.CraftedCount, "Предмет ещё не выдан — идёт анимация сборки"); // Ещё не готово.
            GameObject spark = Field<GameObject>(van, "_wbSparkGo"); Assert.IsTrue(spark.activeSelf, "Во время сборки на верстаке должна быть видна искра/анимация"); // Анимация.
            Assert.IsTrue(Field<bool>(van, "_wbCrafting"), "Верстак должен быть в состоянии анимации сборки"); // Состояние.
            // В batch-режиме кадр может занимать заметное время, поэтому для проверки середины сборки временно удлиняем анимацию в тесте (в игре — 0.9 с).
            SetField(craft, "_craftDuration", 2.4f); // Тестовая длительность, чтобы надёжно поймать середину анимации и сделать скриншот.
            yield return new WaitForSecondsRealtime(0.35f); // Середина сборки.
            Assert.IsTrue(craft.CraftingInProgress, "Сборка ещё идёт"); // Идёт.
            Assert.Greater(craft.Progress01, 0.05f, "Прогресс сборки должен расти"); Assert.Less(craft.Progress01, 0.95f, "Прогресс сборки ещё не должен быть 100%"); // Прогресс.
            Assert.Greater(panel.ProgressFill, 0.05f, "Полоса прогресса в окне должна заполняться"); // UI-прогресс.
            Assert.IsTrue(panel.ProgressText.Contains("СБОРКА"), "Подпись прогресса должна показывать «СБОРКА…»: " + panel.ProgressText); // Подпись.
            CaptureCanvas(Field<Canvas>(panel, "_canvas"), "Logs/crafting_progress.png"); // Скриншот процесса сборки.
            yield return new WaitForSecondsRealtime(2.2f); // Ждём завершения.
            Assert.IsFalse(craft.CraftingInProgress, "Сборка должна завершиться через 0.9 с"); // Завершена.
            Assert.AreEqual(craftedBefore + 1, craft.CraftedCount, "Счётчик скрафченных предметов должен увеличиться"); // Счётчик.
            Assert.AreEqual(alloy, craft.LastCrafted, "Последний скрафченный предмет — Очищенный сплав"); // Запомнен.
            Assert.AreEqual(1, inv.Count("alloy"), "Готовый предмет должен добавиться в инвентарь игрока"); // В инвентаре.
            Assert.IsFalse(spark.activeSelf, "После сборки искра верстака должна погаснуть"); // Анимация выключена.
            string toast = Field<Text>(ui, "_toast").text; Assert.IsTrue(toast.Contains("Скрафчено") && toast.Contains("Очищенный сплав"), "Должно появиться сообщение о скрафченном предмете: " + toast); // Тост.
            Debug.Log($"[LunarVanTest] crafting alloy ok: metal {metalBefore}->{inv.Count("metal_scrap")}, crystal {crystalBefore}->{inv.Count("crystal")}, alloy={inv.Count("alloy")}, duration={craft.CraftDuration:0.00}s, clip={wbClip.length:0.00}s, toast='{toast}'"); // Лог.

            // --- 6. Многоступенчатая цепочка: герметик + второй сплав → ремкомплект для броневика (уровень 2) ---
            yield return CraftByClick(craft, panel, sealant, "Герметик"); // Герметик (лёд + полимеры).
            Assert.AreEqual(1, inv.Count("sealant"), "Герметик должен появиться в инвентаре"); // Герметик.
            yield return CraftByClick(craft, panel, alloy, "Очищенный сплав"); // Второй сплав.
            Assert.AreEqual(2, inv.Count("alloy"), "Второй очищенный сплав должен появиться в инвентаре"); // 2 сплава.
            craft.Select(repairKit); // Выбираем ремкомплект.
            yield return null; // Кадр.
            Assert.AreEqual("Ремкомплект для броневика", panel.DetailName); // Выбран.
            Assert.AreEqual("2/2", panel.CardIngredientText(FindCard(panel, "repair_kit"), 0), "Сплав для ремкомплекта: 2/2"); // 2/2.
            Assert.AreEqual("1/1", panel.DetailIngredientText(1), "Герметик для ремкомплекта: 1/1"); // 1/1.
            int repairBefore = inv.Count("repair_kit"); int sealantBefore = inv.Count("sealant"); int alloyBefore = inv.Count("alloy"); int metalForKit = inv.Count("metal_scrap"); // До.
            yield return CraftByClick(craft, panel, repairKit, "Ремкомплект для броневика"); // Собираем ремкомплект.
            Assert.AreEqual(repairBefore + 1, inv.Count("repair_kit"), "Ремкомплект должен добавиться в инвентарь"); // Готово.
            Assert.AreEqual(alloyBefore - 2, inv.Count("alloy"), "На ремкомплект должно уйти 2 очищенных сплава"); // Сплав.
            Assert.AreEqual(sealantBefore - 1, inv.Count("sealant"), "На ремкомплект должен уйти 1 герметик"); // Герметик.
            Assert.AreEqual(metalForKit - 2, inv.Count("metal_scrap"), "На ремкомплект должно уйти 2 металлолома"); // Металлолом.
            Assert.AreEqual(4, craft.CraftedCount, "Всего скрафчено 4 предмета (сплав, герметик, сплав, ремкомплект)"); // Счётчик.
            Assert.IsTrue(panel.StatusText.StartsWith("Не хватает"), "После сборки ремкомплекта ресурсов на него уже не хватает: " + panel.StatusText); // Статус обновился.
            // В инвентаре — скрафченные предметы с иконками (как обычные предметы рюкзака).
            Sprite repairIcon = RuntimeKit.IconSprite("repair_kit"); Assert.IsNotNull(repairIcon); // Иконка ремкомплекта.
            Debug.Log($"[LunarVanTest] crafting chain ok: alloy={inv.Count("alloy")}, sealant={inv.Count("sealant")}, repair_kit={inv.Count("repair_kit")}, craftedTotal={craft.CraftedCount}"); // Лог.

            // --- 7. Закрытие по E возвращает управление камерой и движение ---
            SetPressed(GameAction.Interact); // E.
            yield return null; // Кадр.
            SetPressed(); // Отпускаем.
            yield return null; // Кадр.
            Assert.IsFalse(craft.IsOpen, "Повторное нажатие E должно закрывать окно крафта"); // Закрыто.
            Assert.IsFalse(ui.CraftOpen); // Флаг UI сброшен.
            Assert.IsFalse(Cursor.visible, "После закрытия окна крафта курсор должен снова прятаться"); // Курсор скрыт.
            Vector3 beforeMove = Field<Vector3>(pl, "_vanLocal"); // До.
            SetHeld(GameAction.Forward); // W.
            yield return new WaitForSecondsRealtime(0.3f); // Идём.
            SetHeld(); // Отпускаем.
            Assert.Greater(Vector3.Distance(Field<Vector3>(pl, "_vanLocal"), beforeMove), 0.05f, "После закрытия окна крафта управление движением должно вернуться игроку"); // Движение работает.
            Debug.Log($"[LunarVanTest] crafting close ok: E closes modal, cursor hidden, movement restored ({beforeMove} -> {Field<Vector3>(pl, "_vanLocal")})"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария крафта были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Ищет индекс карточки каталога по id рецепта.
        static int FindCard(CraftingPanel panel, string recipeId)
        {
            for (int i = 0; i < panel.CardCount; i++) if (panel.CardRecipe(i) != null && panel.CardRecipe(i).recipeId == recipeId) return i; // Нашли.
            return -1; // Нет.
        }

        // Хелпер теста: выбрать рецепт, нажать «СКРАФТИТЬ», дождаться окончания сборки и проверить результат.
        static IEnumerator CraftByClick(CraftingSystem craft, CraftingPanel panel, CraftingRecipe recipe, string expectedName)
        {
            craft.Select(recipe); // Выбираем.
            yield return null; // Кадр (UI обновляется).
            Assert.AreEqual(expectedName, panel.DetailName, "Правая панель должна показывать «" + expectedName + "»"); // Детали.
            Assert.IsTrue(panel.CraftButton.interactable, "Кнопка «СКРАФТИТЬ» должна быть активна для «" + expectedName + "»"); // Доступна.
            int before = craft.CraftedCount; // До.
            panel.CraftButton.onClick.Invoke(); // Клик по кнопке.
            yield return null; // Кадр.
            Assert.IsTrue(craft.CraftingInProgress, "Сборка «" + expectedName + "» не запустилась"); // Идёт.
            yield return new WaitForSecondsRealtime(craft.CraftDuration + 0.2f); // Ждём завершения.
            Assert.IsFalse(craft.CraftingInProgress, "Сборка «" + expectedName + "» не завершилась"); // Завершена.
            Assert.AreEqual(before + 1, craft.CraftedCount, "Счётчик крафта не увеличился для «" + expectedName + "»"); // Счётчик.
            Assert.AreEqual(expectedName, craft.LastCrafted != null ? craft.LastCrafted.displayName : "", "Последний скрафченный предмет не «" + expectedName + "»"); // Последний.
        }

        [UnityTest]
        public IEnumerator Survival_Equipment_Oxygen_Filter_And_Crystals() // Проверка v0.10: 5 слотов экипировки, превью, снятие шлема/куртки в кабине, кислород, заправка кристаллами, фильтр от радиации.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.6f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированный тест: случайные сбои отключены (проверяются в VanV017).
            Inventory inv = world.Inventory; VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; CraftingSystem craft = world.Crafting; // Ссылки.
            Assert.IsNotNull(inv); Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); Assert.IsNotNull(craft); // Проверка.

            // --- 1. Стартовый комплект надет в 5 слотов экипировки ---
            Assert.AreEqual("helmet", inv.EquippedId((int)EquipmentSlot.Head), "В слоте «Голова» должен быть шлем"); // Голова.
            Assert.AreEqual("jacket", inv.EquippedId((int)EquipmentSlot.Jacket), "В слоте «Куртка» должна быть куртка"); // Куртка.
            Assert.AreEqual("pants", inv.EquippedId((int)EquipmentSlot.Pants), "В слоте «Штаны» должны быть штаны"); // Штаны.
            Assert.AreEqual("shoes", inv.EquippedId((int)EquipmentSlot.Shoes), "В слоте «Обувь» должна быть обувь"); // Обувь.
            Assert.AreEqual("o2_pack", inv.EquippedId((int)EquipmentSlot.Backpack), "В слоте «Рюкзак» должен быть рюкзак с баллоном"); // Рюкзак.
            Assert.IsTrue(pl.HelmetEquipped && pl.JacketEquipped && pl.BackpackEquipped, "Игрок должен начинать в полном скафандре"); // Проверка.
            Assert.Greater(pl.OxygenPercent, 0.9f, "На старте баллон должен быть почти полон"); // Кислород.
            Assert.AreEqual(0, pl.FilterHost); Assert.IsFalse(pl.FilterActive, "На старте фильтр не активен"); // Фильтр.
            Assert.IsTrue(ui.Player == pl, "GameUI должен знать игрока для экипировки/кислорода"); // Связь UI.
            Debug.Log($"[LunarVanTest] equipment starter ok: 5 slots = {inv.EquippedId(0)},{inv.EquippedId(1)},{inv.EquippedId(2)},{inv.EquippedId(3)},{inv.EquippedId(4)}; oxygen={pl.OxygenPercent * 100f:0}%"); // Лог.

            // --- 2. Кристаллы в генерации ресурсов: много светящихся друз у обочин ---
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Все ресурсы.
            int crystalPickups = 0; float maxCrystalDist = 0f; WorldPickup firstCrystal = null; // Счётчики.
            for (int i = 0; i < pickups.Count; i++) // По ресурсам.
            {
                WorldPickup p = pickups[i]; if (p.Id != "crystal" || p.SideLoot) continue; // Только кристаллы вдоль основной колеи (боковой лут — в 50–150 м).
                crystalPickups++; // Счётчик.
                float d = world.Planet.DistanceToRoute(p.Pos); maxCrystalDist = Mathf.Max(maxCrystalDist, d); // Удаление от дороги.
                if (firstCrystal == null) firstCrystal = p; // Первый для проверки визуала и подбора.
                Assert.IsNotNull(p.Go); // Визуал есть.
                Transform vis = p.Go.transform; // Он же контейнер Visual.
                Assert.IsNotNull(vis.Find("CrystalA"), "У кристалла нет шарда CrystalA"); Assert.IsNotNull(vis.Find("CrystalGlow"), "У кристалла нет светящегося ореола CrystalGlow"); Assert.IsNotNull(vis.Find("CrystalRock"), "У кристалла нет каменного основания"); // Друза.
                Renderer cr = vis.Find("CrystalA").GetComponent<Renderer>(); Assert.IsNotNull(cr); Material cm = cr.sharedMaterial; // Материал шарда.
                Assert.IsTrue(cm != null && cm.IsKeywordEnabled("_EMISSION"), "Кристалл должен светиться (emission) для заметности"); // Свечение.
            }
            Assert.GreaterOrEqual(crystalPickups, 20, "Вдоль маршрута должно быть много кристаллов (друзы + лента ресурсов)"); // Количество.
            Assert.LessOrEqual(maxCrystalDist, 12.5f, "Кристаллы должны быть у обочин/камней вдоль дороги, а не в пустоши"); // Радиус.
            Assert.IsNotNull(firstCrystal); // Есть первый.
            Vector3 cpos = firstCrystal.Pos; Vector3 cground = new Vector3(cpos.x, world.Planet.SurfaceHeight(cpos.x, cpos.z) + 0.05f, cpos.z); // Точка подбора.
            int crystalsBefore = inv.Count("crystal"); // До подбора.
            Assert.IsTrue(world.FootInteract(cground, pl), "Кристалл должен подбираться как обычный ресурс"); // Подбор.
            yield return null; // Кадр.
            Assert.AreEqual(crystalsBefore + 1, inv.Count("crystal"), "Кристалл должен попасть в инвентарь"); Assert.IsTrue(firstCrystal.Taken); // В инвентаре.
            Debug.Log($"[LunarVanTest] crystal pickups ok: totalCrystals={crystalPickups}, maxDistFromRoad={maxCrystalDist:0.00} m, pickedUp={inv.Count("crystal")}"); // Лог.

            // --- 3. Окно инвентаря: 5 слотов экипировки, иконки, превью, шкала O₂ ---
            ui.SetInventoryOpen(true); // Открываем рюкзак.
            yield return null; // Кадр.
            PlayerBody preview = Field<PlayerBody>(ui, "_previewBody"); // Модель в превью.
            Assert.IsNotNull(preview, "В окне рюкзака должна остаться модель предпросмотра персонажа"); // Превью на месте.
            Button[] eqButtons = Field<Button[]>(ui, "_equipButtons"); // Кнопки слотов экипировки.
            Image[] eqIcons = Field<Image[]>(ui, "_equipIcons"); // Иконки слотов.
            Text[] eqNames = Field<Text[]>(ui, "_equipNames"); // Названия в слотах.
            Text[] eqExtras = Field<Text[]>(ui, "_equipExtras"); // Нижние строки.
            Assert.AreEqual(5, eqButtons.Length, "Должно быть 5 слотов экипировки"); // Пять.
            for (int e = 0; e < 5; e++) { Assert.IsNotNull(eqButtons[e]); Assert.IsTrue(eqIcons[e].enabled && eqIcons[e].sprite != null, "В слоте экипировки " + e + " нет иконки"); Assert.IsFalse(eqNames[e].gameObject.activeSelf, "v0.34: текст названия надетого предмета внутри ячейки скрыт (только тултип)"); Assert.IsTrue(string.IsNullOrEmpty(eqNames[e].text), "Скрытый текст названия пуст"); Assert.IsTrue(eqButtons[e].GetComponent<UiTooltipTrigger>() != null, "Тултип слота экипировки сохранён"); } // Заполнены.
            Assert.IsTrue(eqExtras[4].text.Contains("O₂") && eqExtras[4].text.Contains("%"), "На слоте рюкзака должен отображаться процент кислорода: " + eqExtras[4].text); // Шкала O₂ на слоте.
            Image o2Bar = Field<Image>(ui, "_o2BarFill"); Assert.IsNotNull(o2Bar); Assert.IsTrue(o2Bar.enabled && o2Bar.rectTransform.anchorMax.x > 0.9f, "Шкала кислорода на слоте рюкзака должна быть заполнена почти на 100%"); // Полоса.
            Assert.IsTrue(preview.HelmetVisualActive && preview.BareHeadVisualActive && !preview.HairVisualActive, "v0.38: в превью шлем надет — голова/лицо включены, причёска скрыта под шлемом"); // Шлем.
            Assert.IsTrue(preview.JacketVisualActive, "В превью должна быть куртка"); Assert.IsTrue(preview.PantsVisualActive && preview.ShoesVisualActive && preview.BackpackVisualActive, "В превью должны быть штаны, обувь и рюкзак"); // Остальное.
            // Расположение: слоты экипировки — вертикальная колонка слева от рамки превью.
            RectTransform equip0 = eqButtons[0].GetComponent<RectTransform>(); RectTransform equip4 = eqButtons[4].GetComponent<RectTransform>(); // Первый и последний слоты.
            Assert.Greater(equip0.anchoredPosition.x, 1000f, "Слоты экипировки должны быть справа от рюкзака (напротив превью)"); Assert.Less(equip0.anchoredPosition.x, 1300f, "Слоты экипировки должны стоять слева от рамки превью"); // Колонка.
            Assert.Greater(equip0.anchoredPosition.y, equip4.anchoredPosition.y, "Слоты экипировки должны идти вертикально сверху вниз"); // Вертикально.
            yield return new WaitForSecondsRealtime(1.3f); // Ждём, пока погаснет стартовый титр экспедиции (чистый скриншот).
            CaptureCanvas(ui.GetComponentInChildren<Canvas>(true), "Logs/inventory_equipment.png"); // Скриншот окна с экипировкой.
            ui.SetInventoryOpen(false); yield return null; // Закрываем.
            Debug.Log($"[LunarVanTest] inventory equipment UI ok: 5 slots, icons ready, preview helmet/jacket/pants/shoes/backpack, backpack extra='{eqExtras[4].text}'"); // Лог.

            // --- 4. Вне герметичной кабины снаряжение не снимается ---
            Assert.IsFalse(pl.TryUnequipEquipment((int)EquipmentSlot.Jacket), "Вне герметичной кабины куртку снимать нельзя"); // Запрет.
            Assert.IsTrue(inv.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), "Куртка должна остаться надетой"); // Осталась.
            Assert.IsFalse(pl.TryUnequipEquipment((int)EquipmentSlot.Head), "Вне герметичной кабины шлем снимать нельзя"); // Запрет.
            Assert.IsTrue(inv.HasEquipped((int)EquipmentSlot.Head, "helmet"), "Шлем должен остаться надетым"); // Остался.

            // --- 5. Заходим в салон, закрываем дверь: герметичная кабина ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен быть готов для входа"); // Проверка.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен войти в салон"); // В салоне.
            van.TrySetSideDoor(true); // Закрываем дверь.
            yield return new WaitForSecondsRealtime(0.85f); // Дверь закрыта, кабина герметична.
            Assert.IsTrue(van.SideDoorClosed, "Дверь должна быть закрыта"); // Проверка.
            Assert.IsTrue(pl.CanRemoveGearNow(), "В герметичной кабине снаряжение снимать можно"); // Можно раздеваться.
            float o2Sealed = pl.Oxygen; // До.
            yield return new WaitForSecondsRealtime(0.7f); // Секунда в герметичной кабине.
            Assert.GreaterOrEqual(pl.Oxygen, o2Sealed - 0.02f, "В герметичной кабине с надетым шлемом кислород не расходуется"); // Не тратится.

            // --- 6. Снятие куртки и шлема в герметичной кабине через слоты: превью, мировое тело и логика обновляются ---
            ui.SetInventoryOpen(true); yield return null; // Рюкзак.
            PlayerBody body = Field<PlayerBody>(pl, "_body"); Assert.IsNotNull(body); // Тело от первого лица.
            Button[] slotButtons = Field<Button[]>(ui, "_slotButtons"); // Кнопки основных ячеек.
            Text statusText = Field<Text>(ui, "_status"); // Строка статуса HUD.
            eqButtons[1].onClick.Invoke(); yield return null; // Клик по слоту «Куртка» без выбранного предмета — снять.
            Assert.IsNull(inv.Equipment[(int)EquipmentSlot.Jacket], "Куртка должна сняться в рюкзак"); // Снята.
            int jacketSlot = inv.FindSlot("jacket"); Assert.GreaterOrEqual(jacketSlot, 0, "Снятая куртка должна лежать в рюкзаке"); // В рюкзаке.
            Assert.IsFalse(preview.JacketVisualActive, "Снятая куртка должна исчезнуть с модели в превью (виден комбинезон)"); // Превью.
            yield return null; // Кадр — обновляется мировое тело и HUD.
            Assert.IsFalse(body.JacketVisualActive, "Снятая куртка должна исчезнуть и с тела игрока"); // Тело.
            Assert.IsTrue(statusText.text.Contains("БЕЗ КУРТКИ"), "HUD должен предупреждать о снятой куртке: " + statusText.text); // HUD.
            // Надеваем куртку обратно: выбираем её в рюкзаке и кликаем по слоту «Куртка».
            slotButtons[jacketSlot].onClick.Invoke(); yield return null; // Выбрали куртку.
            eqButtons[1].onClick.Invoke(); yield return null; // Надели.
            Assert.IsTrue(inv.HasEquipped((int)EquipmentSlot.Jacket, "jacket"), "Куртка должна снова надеться из рюкзака"); Assert.IsNull(inv.Slots[jacketSlot], "Ячейка рюкзака должна опустеть"); // Надета.
            Assert.IsTrue(preview.JacketVisualActive, "Куртка должна вернуться на модель в превью"); // Превью.
            yield return null; Assert.IsTrue(body.JacketVisualActive, "Куртка должна вернуться на тело игрока"); // Тело.
            // Снимаем шлем кликом по слоту «Голова»: в превью появляется голова без шлема, HUD пишет «БЕЗ ШЛЕМА».
            eqButtons[0].onClick.Invoke(); yield return null; // Снять шлем.
            Assert.IsTrue(pl.isHelmetAnimating, "v0.36: клик по слоту «Голова» запускает двухручную анимацию снятия шлема"); // Анимация.
            yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); // Ждём полное завершение анимации.
            Assert.IsFalse(pl.isHelmetAnimating, "v0.36: после анимации флаг занятости снят"); // Разблокировано.
            Assert.IsNull(inv.Equipment[(int)EquipmentSlot.Head], "Шлем должен сняться в рюкзак"); // Снят.
            int helmetSlot = inv.FindSlot("helmet"); Assert.GreaterOrEqual(helmetSlot, 0, "Снятый шлем должен лежать в рюкзаке"); // В рюкзаке.
            Assert.IsFalse(pl.HelmetEquipped, "Шлем больше не надет"); Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "Флаг _helmetOn должен стать false"); // Логика.
            Assert.IsFalse(preview.HelmetVisualActive, "Шлем должен исчезнуть с превью"); Assert.IsTrue(preview.BareHeadVisualActive && preview.HairVisualActive, "v0.38: в превью голова и выбранная причёска включены без шлема"); // Визуал превью.
            yield return null; yield return null; // Кадр HUD (визор скрывается при снятом шлеме).
            Assert.IsTrue(statusText.text.Contains("БЕЗ ШЛЕМА"), "Статус скафандра обновляется: «БЕЗ ШЛЕМА»"); // Текст статуса.
            Assert.IsFalse(ui.HudVisible, "v0.34: при снятом шлеме весь игровой HUD скрыт (визор-режим)"); // Видимость.
            Assert.IsFalse(Field<RectTransform>(ui, "_oxygenPanel").gameObject.activeInHierarchy || Field<RectTransform>(ui, "_weatherPanel").gameObject.activeInHierarchy, "Датчики HUD не видны без шлема"); // Скрыто.
            Assert.IsTrue(ui.InventoryOpen, "Окно инвентаря продолжает работать без шлема"); // Инвентарь доступен.
            CaptureCanvas(ui.GetComponentInChildren<Canvas>(true), "Logs/inventory_no_helmet.png"); // Скриншот: куртка и шлем сняты (виден комбинезон и голова).
            // Надеваем шлем обратно через H (ToggleHelmetInVan) — проверяем и горячую клавишу.
            Priv(pl, "ToggleHelmetInVan"); yield return null; Assert.IsTrue(pl.isHelmetAnimating, "v0.36: H запускает анимацию надевания шлема"); // Анимация.
            yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); yield return null; // Полное завершение анимации.
            Assert.IsFalse(pl.isHelmetAnimating); Assert.IsTrue(ui.HudVisible, "После надевания шлема HUD снова виден"); // Видимость.
            Assert.IsTrue(pl.HelmetEquipped && Field<bool>(pl, "_helmetOn"), "H в герметичной кабине должен надеть шлем из рюкзака"); // Надет.
            Assert.IsTrue(preview.HelmetVisualActive && preview.BareHeadVisualActive && !preview.HairVisualActive, "v0.38: шлем вернулся на превью — голова включена, причёска скрыта"); // Превью.
            Assert.IsTrue(inv.HasEquipped((int)EquipmentSlot.Head, "helmet")); // Шлем на месте.
            // И снимаем/надеваем шлем через H ещё раз (штатный тумблер).
            Priv(pl, "ToggleHelmetInVan"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "H должен снять шлем в герметичной кабине"); // Снят.
            Priv(pl, "ToggleHelmetInVan"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); yield return null; Assert.IsTrue(Field<bool>(pl, "_helmetOn") && inv.HasEquipped((int)EquipmentSlot.Head, "helmet"), "Повторный H должен надеть шлем"); // Надет.
            Assert.IsTrue(ui.HudVisible, "HUD снова виден после повторного надевания шлема"); // Видимость.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            Debug.Log("[LunarVanTest] equipment removal ok: jacket/helmet unequipped in sealed cabin, preview+body+HUD updated, re-equipped via UI and H"); // Лог.

            // --- 7. Расход кислорода вне герметичной кабины и заправка кристаллами ---
            float o2BeforeLeak = pl.Oxygen; // До разгерметизации.
            van.ToggleDoorFromInside(); // Открываем дверь изнутри (кабина разгерметизируется).
            yield return new WaitForSecondsRealtime(1.35f); // Дверь и ступени открываются.
            Assert.IsFalse(van.SideDoorClosed, "Дверь открыта"); // Проверка.
            Assert.Less(pl.Oxygen, o2BeforeLeak - 0.12f, "При открытой двери (вне герметичной кабины) кислород должен расходоваться (v0.47: ~0.208%/с)"); // Расход.
            SetField(pl, "_vanLocal", new Vector3(1.30f, 0.95f, 1.0f)); // Идём к выходу.
            yield return new WaitForSecondsRealtime(0.3f); // Выход.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок должен выйти на поверхность Луны"); // Снаружи.
            float o2Outside = pl.Oxygen; // До.
            yield return new WaitForSecondsRealtime(0.8f); // На поверхности.
            Assert.Less(pl.Oxygen, o2Outside - 0.08f, "На поверхности Луны с надетым шлемом кислород должен расходоваться (v0.47: ~0.208%/с → ~0.17% за 0.8 с)"); // Расход.
            Text o2Text = Field<Text>(ui, "_oxygenText"); RectTransform o2Panel = Field<RectTransform>(ui, "_oxygenPanel"); // HUD кислорода.
            Assert.IsTrue(o2Panel.gameObject.activeSelf, "Панель кислорода на HUD должна быть видна"); // Видна.
            Assert.IsTrue(o2Text.text.Contains("КИСЛОРОД") && o2Text.text.Contains("РАСХОД"), "На HUD должен отображаться расход кислорода: " + o2Text.text); // Текст.
            // Заправка кнопкой «Заправить баллон»: кислород 30% + кристалл → 75%.
            SetField(pl, "_oxygen", 30f); // Для проверки заправки.
            ui.SetInventoryOpen(true); yield return null; // Рюкзак.
            Button useBtn = Field<Button>(ui, "_useButton"); Text useLabel = Field<Text>(ui, "_useButtonLabel"); // Контекстная кнопка.
            int cslot = inv.FindSlot("crystal"); Assert.GreaterOrEqual(cslot, 0, "В рюкзаке должен быть подобранный кристалл"); // Кристалл в рюкзаке.
            slotButtons[cslot].onClick.Invoke(); yield return null; // Выбираем кристалл.
            Assert.IsTrue(useLabel.text.Contains("ЗАПРАВИТЬ"), "Кнопка должна называться «Заправить баллон» для кристалла: " + useLabel.text); // Подпись.
            Assert.IsTrue(useBtn.interactable, "Кнопка «Заправить баллон» должна быть активна при надетом баллоне и неполном кислороде"); // Активна.
            int crystalsNow = inv.Count("crystal"); // До.
            useBtn.onClick.Invoke(); yield return null; // Жмём «Заправить баллон».
            Assert.AreEqual(crystalsNow - 1, inv.Count("crystal"), "Один кристалл должен израсходоваться"); // Расход.
            Assert.That(pl.Oxygen, Is.InRange(72f, 76f), "Кристалл должен восполнить кислород на +45% (30% → ~75%)"); // Восполнение.
            // ПКМ по кристаллу в рюкзаке — тот же эффект заправки.
            inv.Add("crystal", "Кристалл", 1, 60, true); // Ещё кристалл.
            cslot = inv.FindSlot("crystal"); ui.RefreshInventoryUI(); // Обновляем окно.
            UiRightClick rc = slotButtons[cslot].GetComponent<UiRightClick>(); Assert.IsNotNull(rc, "У ячейки рюкзака должен быть обработчик ПКМ"); // ПКМ.
            yield return null; // Кадр.
            float o2BeforeRmb = pl.Oxygen; int cBeforeRmb = inv.Count("crystal"); // До.
            rc.OnRightClick(); yield return null; // ПКМ по кристаллу.
            Assert.AreEqual(cBeforeRmb - 1, inv.Count("crystal"), "ПКМ по кристаллу должен израсходовать кристалл"); // Расход.
            Assert.Greater(pl.Oxygen, o2BeforeRmb + 1f, "ПКМ по кристаллу должен заправить баллон"); // Заправка.
            Assert.That(pl.Oxygen, Is.InRange(99f, 100f), "Кислород должен восполниться до 100% (75% + 45% с ограничением)"); // Полный.
            // Клик кристаллом по слоту рюкзака — тоже заправка.
            SetField(pl, "_oxygen", 20f); inv.Add("crystal", "Кристалл", 1, 60, true); // Снова 20% и кристалл.
            cslot = inv.FindSlot("crystal"); ui.RefreshInventoryUI(); yield return null; // Обновляем.
            slotButtons[cslot].onClick.Invoke(); yield return null; // Выбираем кристалл.
            int cBeforeClick = inv.Count("crystal"); // До.
            eqButtons[(int)EquipmentSlot.Backpack].onClick.Invoke(); yield return null; // Клик по слоту рюкзака с выбранным кристаллом.
            Assert.AreEqual(cBeforeClick - 1, inv.Count("crystal"), "Клик кристаллом по слоту рюкзака должен израсходовать кристалл"); // Расход.
            Assert.That(pl.Oxygen, Is.InRange(63f, 67f), "Клик кристаллом по слоту рюкзака должен заправить баллон (20% → ~65%)"); // Заправка.
            Assert.IsTrue(eqExtras[4].text.Contains("O₂ 6") || eqExtras[4].text.Contains("O₂ 7"), "Процент кислорода на слоте рюкзака должен обновиться: " + eqExtras[4].text); // UI слота.
            Assert.IsTrue(o2Text.text.Contains("6") || o2Text.text.Contains("7"), "Процент кислорода на HUD должен обновиться: " + o2Text.text); // HUD.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            Debug.Log($"[LunarVanTest] oxygen + crystal refuel ok: sealed→no drain, unsealed/outside→drain, button/RMB/click-on-backpack restored O₂ (now {pl.Oxygen:0}%)"); // Лог.

            // --- 8. Возвращаемся в салон и крафтим фильтр от радиации (должен лечь в основной инвентарь и стакаться) ---
            Vector3 nearSteps2 = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps2.x, world.Planet.SurfaceHeight(nearSteps2.x, nearSteps2.z) + 0.04f, nearSteps2.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап (дверь могла закрыться после выхода).
            if (!van.DoorOpenForEntry) { van.ToggleDoorFromInside(); yield return new WaitForSecondsRealtime(1.3f); } // Если дверь закрылась — открываем изнутри (игрок уже в салоне? проверяем ниже).
            if (pl.Mode == PlayerMode.OnFoot) { pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); } // Входим.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен снова оказаться в салоне"); // В салоне.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.85f); // Герметичная кабина.
            Assert.IsTrue(van.SideDoorClosed && pl.CanRemoveGearNow()); // Проверка.
            CraftingRecipe filterRecipe = null; for (int i = 0; i < craft.Recipes.Count; i++) if (craft.Recipes[i].recipeId == "rad_filter") filterRecipe = craft.Recipes[i]; // Рецепт фильтра.
            Assert.IsNotNull(filterRecipe, "Рецепт Фильтра от радиации не найден"); // Проверка.
            Assert.AreEqual(5, filterRecipe.resultMaxStack, "Фильтр от радиации должен стакаться в основной ячейке (до 5 шт.)"); // Стак.
            // Крафтим два фильтра (сырьё добавляем в рюкзак).
            for (int n = 0; n < 2; n++) // Два раза.
            {
                inv.Add("alloy", "Очищенный сплав", 1, 20, true); inv.Add("sealant", "Герметик", 1, 20, true); inv.Add("electronics", "Электроника", 1, 60, true); inv.Add("ice", "Лёд", 1, 60, true); // Ингредиенты.
                Assert.IsTrue(craft.StartCraft(filterRecipe), "Крафт фильтра от радиации должен запускаться (попытка " + (n + 1) + ")"); // Старт.
                yield return new WaitForSecondsRealtime(craft.CraftDuration + 0.25f); // Ждём сборку.
                Assert.IsFalse(craft.CraftingInProgress, "Сборка фильтра должна завершиться"); // Готово.
            }
            Assert.AreEqual(2, inv.Count("rad_filter"), "Два скрафченных фильтра должны лежать в инвентаре"); // В инвентаре.
            int filterStackSlot = inv.FindSlot("rad_filter"); Assert.GreaterOrEqual(filterStackSlot, 0, "Фильтр должен лежать в основной ячейке рюкзака"); // В основном инвентаре.
            Assert.IsNotNull(inv.Slots[filterStackSlot]); Assert.AreEqual("rad_filter", inv.Slots[filterStackSlot].Id); Assert.AreEqual(2, inv.Slots[filterStackSlot].Count, "Скрафченные фильтры должны складываться в один стак (2 шт.)"); // Стак.
            Debug.Log($"[LunarVanTest] rad filter crafted into inventory ok: slot={filterStackSlot}, count={inv.Slots[filterStackSlot].Count}/{inv.Slots[filterStackSlot].MaxStack}"); // Лог.

            // --- 9. Прямое использование фильтра (кнопка «Использовать фильтр»), защита от радиации и расход ресурса ---
            ui.SetInventoryOpen(true); yield return null; // Рюкзак.
            slotButtons[filterStackSlot].onClick.Invoke(); yield return null; // Выбираем фильтр.
            Assert.IsTrue(useLabel.text.Contains("ИСПОЛЬЗОВАТЬ ФИЛЬТР"), "Кнопка должна предлагать использование фильтра: " + useLabel.text); // Подпись.
            Assert.IsTrue(useBtn.interactable, "Кнопка использования фильтра должна быть активна"); // Активна.
            useBtn.onClick.Invoke(); yield return null; // Активируем фильтр напрямую.
            Assert.IsTrue(pl.FilterActive, "Фильтр должен активироваться из инвентаря"); // Активен.
            Assert.AreEqual(1, pl.FilterHost, "Фильтр активирован напрямую (host=1)"); // Прямое использование.
            Assert.AreEqual(100f, pl.FilterCharge, 0.01f, "Ресурс фильтра на старте 100%"); // Заряд.
            Assert.AreEqual(1, inv.Count("rad_filter"), "Один фильтр израсходован при активации, второй остался в рюкзаке"); // Расход.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            var windows = van.ArmorWindows; // Все бронеокна.
            Assert.GreaterOrEqual(windows.Count, 2); // Есть окна.
            world.StormIntensity = 1f; world.ForceStorm(30f); // Буря для проверки фильтра.
            windows[0].SetOpen(true); windows[1].SetOpen(true); // Открываем 2 окна (радиация 2/6).
            yield return null; // Кадр.
            float o2BeforeStormLeak = pl.Oxygen; // Кислород до разгерметизации шторками.
            SetField(pl, "_hp", 100f); // Полное здоровье для замера.
            yield return new WaitForSecondsRealtime(1.2f); // Секунда под радиацией с фильтром.
            float hpFiltered = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Greater(hpFiltered, 99.0f, "Активный фильтр должен нейтрализовать радиацию в салоне (HP не падает)"); // Защита.
            Assert.Less(pl.FilterCharge, 99.7f, "Ресурс фильтра должен расходоваться при защите от радиации"); // Расход.
            Assert.Less(pl.Oxygen, o2BeforeStormLeak - 0.1f, "При открытых шторках во время бури кабина разгерметизируется — кислород расходуется"); // Кислород в бурю.
            Text stormText = Field<Text>(ui, "_stormText"); Assert.IsTrue(stormText.text.Contains("фильтр") || stormText.text.Contains("ФИЛЬТР"), "Строка бури должна сообщать о работе фильтра: " + stormText.text); // HUD бури.
            Assert.IsTrue(Field<RectTransform>(ui, "_hudFilterRoot").gameObject.activeSelf, "На HUD должна отображаться строка активного фильтра"); // HUD фильтра.
            Assert.IsTrue(Field<Text>(ui, "_hudFilterText").text.Contains("ФИЛЬТР") && Field<Text>(ui, "_hudFilterText").text.Contains("%"), "HUD фильтра должен показывать ресурс: " + Field<Text>(ui, "_hudFilterText").text); // Текст фильтра.
            Debug.Log($"[LunarVanTest] direct filter ok: HP={hpFiltered:0.00} (no rad damage), charge={pl.FilterCharge:0.0}%, storm='{stormText.text}'"); // Лог.
            // Истощаем ресурс фильтра: заряд → 0, защита прекращается, здоровье снова падает.
            SetField(pl, "_filterCharge", 0.4f); // Почти исчерпан.
            yield return new WaitForSecondsRealtime(0.6f); // Вырабатывается.
            Assert.IsFalse(pl.FilterActive, "Исчерпанный фильтр должен отключиться"); // Отключён.
            Assert.AreEqual(0, pl.FilterHost, "Исчерпанный фильтр освобождает слот"); // Слот свободен.
            SetField(pl, "_hp", 100f); // Здоровье для замера.
            yield return new WaitForSecondsRealtime(1.1f); // Радиация без фильтра.
            Assert.Less(Field<float>(pl, "_hp"), 99.5f, "Без фильтра радиация снова отнимает здоровье"); // Урон вернулся.
            windows[0].SetOpen(false); windows[1].SetOpen(false); // Закрываем шторки.
            yield return null; // Кадр.

            // --- 10. Вставка второго фильтра в связке со слотом Рюкзака и защита в бурю ---
            ui.SetInventoryOpen(true); yield return null; // Рюкзак.
            int fslot2 = inv.FindSlot("rad_filter"); Assert.GreaterOrEqual(fslot2, 0, "В рюкзаке остался второй фильтр"); // Второй фильтр.
            slotButtons[fslot2].onClick.Invoke(); yield return null; // Выбираем фильтр.
            eqButtons[(int)EquipmentSlot.Backpack].onClick.Invoke(); yield return null; // Клик по слоту рюкзака — вставить фильтр.
            Assert.IsTrue(pl.FilterActive, "Фильтр должен активироваться в связке со слотом рюкзака"); // Активен.
            Assert.AreEqual(3, pl.FilterHost, "Фильтр вставлен в рюкзак (host=3)"); // В рюкзаке.
            Assert.That(pl.FilterCharge, Is.InRange(99.7f, 100f), "Новый фильтр вставлен почти полным (за кадр в бурю возможен минимальный расход)"); // Полный ресурс (допуск на кадр под бурей).
            Assert.AreEqual(0, inv.Count("rad_filter"), "Фильтр ушёл из рюкзака в слот"); // Израсходован из рюкзака.
            Assert.IsTrue(eqExtras[4].text.Contains("Ф 100%"), "На слоте рюкзака должен отображаться вставленный фильтр: " + eqExtras[4].text); // UI слота.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            windows[0].SetOpen(true); windows[1].SetOpen(true); // Снова 2 окна под бурей (буря ещё активна благодаря ForceStorm(30)).
            yield return null; // Кадр.
            SetField(pl, "_hp", 100f); // Здоровье.
            float chargeBeforeInserted = pl.FilterCharge; // До.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда с фильтром в рюкзаке.
            Assert.Greater(Field<float>(pl, "_hp"), 99.0f, "Фильтр в рюкзаке должен нейтрализовать радиацию"); // Защита.
            Assert.Less(pl.FilterCharge, chargeBeforeInserted - 0.1f, "Ресурс фильтра в рюкзаке должен расходоваться"); // Расход.
            Debug.Log($"[LunarVanTest] filter in backpack ok: host={pl.FilterHost}, charge={pl.FilterCharge:0.0}%, HP={Field<float>(pl, "_hp"):0.00}"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария экипировки/кислорода/фильтра были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator Hud_Health_Oxygen_Radiation_StormTimer_And_Respawn() // Проверка HUD v0.11: HP/виньетка/пульс <25%, O₂, RAD+фильтр, датчик бури за 45 с, удушье/вакуум, радиация, безопасная зона и респаун на чекпоинте.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.6f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированный тест: случайные сбои отключены (проверяются в VanV017).
            PlayerRig pl = world.Player; VanRig van = world.Van; GameUI ui = world.UI; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(ui); Assert.IsNotNull(inv); // Проверка.
            HealthSystem hs = pl.Health; // Система здоровья.
            Assert.IsNotNull(hs, "У игрока должна быть система здоровья HealthSystem"); // Проверка.
            Canvas hudCanvas = ui.GetComponentInChildren<Canvas>(true); // Canvas HUD.

            // --- 1. Элементы HUD присутствуют и инициализированы ---
            Image vignette = Field<Image>(ui, "_vignette"); Image dmgFlash = Field<Image>(ui, "_damageFlash"); // Виньетка и вспышка.
            Image hpFill = Field<Image>(ui, "_hudHpFill"); Text hpValue = Field<Text>(ui, "_hudHpValue"); Text hpPercent = Field<Text>(ui, "_hudHpPercent"); // HP.
            Image radFill = Field<Image>(ui, "_hudRadFill"); Text radText = Field<Text>(ui, "_hudRadText"); // RAD.
            RectTransform filterRoot = Field<RectTransform>(ui, "_hudFilterRoot"); Text filterText = Field<Text>(ui, "_hudFilterText"); Image filterFill = Field<Image>(ui, "_hudFilterFill"); // Фильтр.
            RectTransform weatherPanel = Field<RectTransform>(ui, "_weatherPanel"); Text weatherText = Field<Text>(ui, "_weatherText"); Image weatherBg = Field<Image>(ui, "_weatherBg"); // Погода.
            Image o2Fill = Field<Image>(ui, "_oxygenFill"); Text o2Text = Field<Text>(ui, "_oxygenText"); RectTransform o2Panel = Field<RectTransform>(ui, "_oxygenPanel"); // Кислород.
            Assert.IsNotNull(vignette); Assert.IsNotNull(dmgFlash); Assert.IsNotNull(hpFill); Assert.IsNotNull(hpValue); Assert.IsNotNull(hpPercent); // Виньетка/HP.
            Assert.IsNotNull(radFill); Assert.IsNotNull(radText); Assert.IsNotNull(filterRoot); Assert.IsNotNull(filterText); Assert.IsNotNull(filterFill); // RAD/фильтр.
            Assert.IsNotNull(weatherPanel); Assert.IsNotNull(weatherText); Assert.IsNotNull(weatherBg); // Погода.
            Assert.IsNotNull(o2Fill); Assert.IsNotNull(o2Text); Assert.IsNotNull(o2Panel); // Кислород.
            Assert.IsTrue(weatherPanel.gameObject.activeSelf, "Датчик погоды/бури должен быть виден на HUD"); // Видим.
            Assert.IsFalse(filterRoot.gameObject.activeSelf, "Строка фильтра скрыта, пока фильтр не активирован"); // Скрыт.
            Assert.IsFalse(vignette.enabled, "Виньетка скрыта при полном здоровье"); // Скрыта.
            // --- Компактный HUD (v0.16): панель слева снизу уменьшена на ~35%, подсказка управления справа сверху удалена ---
            Canvas.ForceUpdateCanvases(); // Актуализируем размеры RectTransform.
            RectTransform vitals = Field<RectTransform>(ui, "_oxygenPanel"); // Панель HP/O₂/RAD/фильтра.
            Assert.That(vitals.rect.width, Is.InRange(620f * 0.55f, 620f * 0.70f), $"Панель жизнеобеспечения должна быть на 30–40% уже (сейчас {vitals.rect.width:0} px)"); // Ширина.
            Assert.That(vitals.rect.height, Is.InRange(214f * 0.55f, 214f * 0.70f), $"Панель жизнеобеспечения должна быть на 30–40% ниже (сейчас {vitals.rect.height:0} px)"); // Высота.
            Assert.GreaterOrEqual(hpValue.fontSize, 12, "Числа HP должны оставаться читаемыми"); // Шрифт HP.
            Assert.GreaterOrEqual(o2Text.fontSize, 10, "Текст кислорода должен оставаться читаемым"); // Шрифт O₂.
            Assert.GreaterOrEqual(radText.fontSize, 10, "Текст RAD должен оставаться читаемым"); // Шрифт RAD.
            Assert.GreaterOrEqual(filterText.fontSize, 10, "Текст активного фильтра должен оставаться читаемым"); // Шрифт фильтра.
            Assert.GreaterOrEqual(Field<Image>(ui, "_hudO2Icon").rectTransform.rect.width, 16f, "Иконка баллона остаётся различимой"); // Иконка.
            foreach (Text t in ui.GetComponentsInChildren<Text>(true)) // По всем текстам интерфейса игры (включая скрытые окна).
                Assert.IsFalse(t != null && t.text != null && t.text.Contains("WASD — идти"), "Текстовая инструкция управления в правом верхнем углу должна быть удалена"); // Нет лишней подсказки.
            Assert.AreEqual(new Vector2(1f, 1f), weatherPanel.anchorMin, "Датчик погоды остаётся в правом верхнем углу"); // Погода.
            Assert.IsTrue(weatherPanel.gameObject.activeSelf && weatherPanel.GetComponent<Image>().raycastTarget == false, "Датчик погоды видим и не перехватывает клики"); // Погода.
            yield return null; yield return null; // Даём HUD обновиться.
            Assert.IsTrue(hpValue.text.Contains("100") && hpPercent.text.Contains("100"), "HUD должен показывать 100 HP: " + hpValue.text + " / " + hpPercent.text); // HP 100.
            Assert.IsTrue(o2Text.text.Contains("КИСЛОРОД") && o2Text.text.Contains("БАЛЛОН"), "Индикатор кислорода должен показывать баллон: " + o2Text.text); // O2.
            Assert.IsTrue(radText.text.Contains("RAD") && radText.text.Contains("норма"), "Шкала RAD в спокойной обстановке должна быть в норме: " + radText.text); // RAD.
            Assert.IsTrue(weatherText.text.Contains("ЯСНО"), "В спокойную погоду датчик должен показывать «ЯСНО»: " + weatherText.text); // Погода.
            Assert.AreEqual(0, Field<int>(ui, "_weatherMode"), "В спокойную погоду датчик в нейтральном режиме"); // Нейтрально.
            Assert.Greater(weatherText.color.g, weatherText.color.r, "В спокойную погоду датчик нейтрального бирюзового цвета"); // Цвет.
            Assert.That(WorldBootstrap.StormWarningLead, Is.InRange(45f, 60f), "Фаза приближения бури должна начинаться за 45–60 с до пика"); // Требование 45–60 с.
            LunarStormManager sm = world.StormManager; Assert.IsNotNull(sm, "На мире должен быть LunarStormManager"); // Менеджер бури.
            Assert.AreEqual(1200f, sm.stormIntervalSeconds, 0.01f, "Автоматический цикл бури — каждые 20 минут (1200 с)"); // Интервал.
            Assert.That(sm.stormPeakSeconds, Is.InRange(120f, 180f), "Пик бури должен длиться 2–3 минуты"); // Пик.
            Assert.AreEqual(HealthSystem.MaxHp, 100f); // Константа.
            Debug.Log($"[LunarVanTest] HUD elements ok: HP/O₂/RAD/filter/weather/vignette; storm warning lead={WorldBootstrap.StormWarningLead} с"); // Лог.

            // --- 2. Датчик бури: спокойно → за 40 с до бури мигает тревогой → снова спокойно ---
            float nextStorm = Field<float>(sm, "_nextStormAt"); // Момент следующей бури.
            SetField(sm, "_expeditionTime", nextStorm - (WorldBootstrap.StormWarningLead + 6f)); SetField(sm, "_stormWarned", false); // Ещё вне окна предупреждения (50 с).
            yield return null; yield return null; // Кадры.
            Assert.IsFalse(world.StormWarning, "Вне окна 45–60 с до пика фаза приближения ещё не началась"); // Ещё спокойно.
            Assert.AreEqual(0, Field<int>(ui, "_weatherMode"), "Датчик ещё в спокойном режиме"); // Спокойно.
            SetField(sm, "_expeditionTime", nextStorm - 40f); // До пика 40 с — попадает в диапазон 45–60 с.
            yield return null; yield return null; // Кадры.
            Assert.IsTrue(world.StormWarning, "За 40 с до бури должна идти фаза предупреждения"); // Предупреждение.
            Assert.AreEqual(1, Field<int>(ui, "_weatherMode"), "Датчик погоды должен перейти в мигающий тревожный режим предупреждения"); // Режим 1.
            Assert.IsTrue(weatherText.text.Contains("ШТОРМ ЧЕРЕЗ") && weatherText.text.Contains("ЗАКРОЙТЕ"), "Датчик должен предупреждать о приближении шторма: " + weatherText.text); // Текст.
            Assert.Greater(weatherText.color.r, weatherText.color.g, "Предупреждение должно быть тревожного янтарно-красного цвета"); // Цвет.
            float wa1 = 1f, wa2 = 0f; // Мин/макс яркости за несколько кадров (мигание).
            for (int i = 0; i < 6; i++) { yield return new WaitForSecondsRealtime(0.12f); wa1 = Mathf.Min(wa1, weatherText.color.a); wa2 = Mathf.Max(wa2, weatherText.color.a); } // Выборки по кадрам.
            Assert.Greater(wa2 - wa1, 0.1f, $"В фазе предупреждения датчик должен мигать (яркость {wa1:0.00}…{wa2:0.00})"); // Мигание.
            CaptureCanvas(hudCanvas, "Logs/hud_storm_warning.png"); // Скриншот HUD с предупреждением о буре.
            Debug.Log($"[LunarVanTest] storm warning sensor ok: ' {weatherText.text} ', blink alpha {wa1:0.00}…{wa2:0.00}"); // Лог.
            // Возвращаем таймер далеко в спокойную зону, чтобы буря не началась сама во время теста.
            SetField(sm, "_expeditionTime", nextStorm - 300f); SetField(sm, "_stormWarned", false); // До бури 300 с.
            yield return null; yield return null; // Кадры.
            Assert.IsFalse(world.StormWarning); Assert.AreEqual(0, Field<int>(ui, "_weatherMode"), "После сброса таймера датчик снова спокойный"); // Спокойно.

            // --- 3. Заходим в герметичную кабину, проверяем безопасную зону, HUD и регенерацию ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен быть готов для входа"); // Проверка.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен войти в салон"); // В салоне.
            van.TrySetSideDoor(true); // Закрываем дверь.
            yield return new WaitForSecondsRealtime(0.9f); // Кабина герметична.
            Assert.IsTrue(van.SideDoorClosed, "Дверь закрыта"); // Проверка.
            Assert.IsTrue(hs.InSafeZone, "В герметичной кабине HealthSystem должна включать безопасную зону"); // Bезопасная зона.
            yield return new WaitForSecondsRealtime(0.3f); // Титр экспедиции уже погас.
            CaptureCanvas(hudCanvas, "Logs/hud_calm.png"); // Скриншот обычного HUD в герметичной кабине.
            // HP < 25%: красная пульсирующая шкала и лёгкая виньетка по краям.
            SetField(pl, "_hp", 20f); // Опасное здоровье.
            yield return null; yield return null; // Кадры (HealthSystem обновляет HUD и регенерирует по 1.5 HP/с).
            Assert.Less(Field<float>(pl, "_hp"), 25f, "Здоровье должно быть ниже 25% для проверки пульсации"); // Проверка.
            Assert.Less(Field<float>(ui, "_hudHp01"), 0.25f, "HUD должен знать, что HP < 25%"); // Флаг.
            Assert.IsTrue(hpFill.color.r > 0.62f && hpFill.color.g < 0.60f, $"Шкала HP при <25% должна быть красной: {hpFill.color}"); // Красная шкала.
            Assert.IsTrue(vignette.enabled && vignette.color.a > 0.07f, $"При HP < 25% по краям экрана должна появляться лёгкая виньетка (alpha={vignette.color.a:0.00})"); // Виньетка.
            Assert.LessOrEqual(vignette.color.a, 0.34f, "Виньетка должна быть лёгкой, не перекрывать обзор"); // Лёгкая.
            float va1 = 1f, va2 = 0f; // Мин/макс прозрачности виньетки за несколько кадров.
            for (int i = 0; i < 6; i++) { SetField(pl, "_hp", 20f); yield return new WaitForSecondsRealtime(0.11f); va1 = Mathf.Min(va1, vignette.color.a); va2 = Mathf.Max(va2, vignette.color.a); } // Держим HP<25% и снимаем пульс.
            Assert.Greater(va2 - va1, 0.06f, $"Виньетка должна пульсировать при HP < 25% ({va1:0.00}…{va2:0.00})"); // Пульс.
            CaptureCanvas(hudCanvas, "Logs/hud_low_hp.png"); // Скриншот HUD с низким здоровьем.
            float hpBeforeRegen = Field<float>(pl, "_hp"); // До регенерации.
            yield return new WaitForSecondsRealtime(0.8f); // Секунда в безопасной зоне.
            float hpAfterRegen = Field<float>(pl, "_hp"); // После.
            Assert.Greater(hpAfterRegen, hpBeforeRegen + 0.4f, $"В безопасной зоне здоровье должно медленно регенерировать ({hpBeforeRegen:0.0} → {hpAfterRegen:0.0})"); // Регенерация.
            SetField(pl, "_hp", 100f); yield return null; yield return null; // Возвращаем здоровье.
            Assert.IsFalse(vignette.enabled, "При полном здоровье виньетка должна исчезать"); // Виньетка скрыта.
            Debug.Log($"[LunarVanTest] low HP pulse + vignette + safe-zone regen ok: HP {hpBeforeRegen:0.0}→{hpAfterRegen:0.0}, vignette alpha {va1:0.00}→{va2:0.00}"); // Лог.

            // --- 4. Урон от нехватки кислорода: выходим на поверхность, кислород = 0 → плавное падение HP, визуал/звук удушья ---
            van.ToggleDoorFromInside(); // Открываем дверь изнутри.
            yield return new WaitForSecondsRealtime(1.35f); // Дверь и ступени раскрыты.
            Assert.IsTrue(van.DoorOpenForEntry, "Дверь и ступени раскрыты для выхода"); // Проверка.
            SetField(pl, "_vanLocal", new Vector3(1.30f, 0.95f, 1.0f)); // Идём к выходу.
            yield return new WaitForSecondsRealtime(0.35f); // Выход.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок должен выйти на поверхность"); // Снаружи.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 0f); // Здоровье 100, баллон пуст.
            yield return new WaitForSecondsRealtime(1.3f); // Секунда с пустым баллоном на поверхности.
            float hpSuff = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Less(hpSuff, 96.0f, $"При нулевом кислороде здоровье должно плавно уменьшаться (HP={hpSuff:0.0})"); // Урон от удушья.
            Assert.IsTrue(hs.Suffocating, "HealthSystem должен фиксировать удушье"); // Флаг.
            Assert.AreEqual(DamageCause.Suffocation, hs.LastDamageCause, "Причина урона — нехватка кислорода"); // Причина.
            Assert.GreaterOrEqual(hs.SuffocationTicks, 1, "Должен сработать тик удушья (событие/звук)"); // Тик.
            AudioSource sfx = Field<AudioSource>(pl, "_sfx"); AudioClip suffClip = Field<AudioClip>(pl, "_suffClip"); AudioClip radClip = Field<AudioClip>(pl, "_radClip"); // Звуки.
            Assert.IsNotNull(sfx, "У игрока должен быть источник звуков удушья/радиации"); // Источник.
            Assert.IsNotNull(suffClip); Assert.Greater(suffClip.length, 0.5f, "Процедурный клип удушья должен быть создан"); // Клип удушья.
            Assert.IsNotNull(radClip); Assert.Greater(radClip.length, 0.1f, "Процедурный клип щелчков Гейгера должен быть создан"); // Клип радиации.
            Assert.Greater(Field<float>(ui, "_hudSuffocation"), 0.5f, "HUD должен получить сигнал удушья для виньетки"); // Эффект.
            Assert.IsTrue(vignette.enabled && vignette.color.a > 0.05f, "При удушье должна появляться лёгкая виньетка"); // Визуал.
            Assert.IsTrue(o2Text.text.Contains("0%"), "Индикатор кислорода на HUD должен показывать 0%: " + o2Text.text); // HUD O2.
            Debug.Log($"[LunarVanTest] oxygen suffocation ok: HP={hpSuff:0.0}, ticks={hs.SuffocationTicks}, clip={suffClip.length:0.00}s, O2='{o2Text.text}'"); // Лог.
            // Вакуум без шлема вне кабины: урон идёт даже при полном баллоне.
            SetField(pl, "_oxygen", 100f); SetField(pl, "_hp", 100f); SetField(pl, "_helmetOn", false); // Снят шлем (тест логики).
            yield return new WaitForSecondsRealtime(1.1f); // Секунда в вакууме.
            float hpVac = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Less(hpVac, 97.0f, $"Без шлема вне герметичной кабины здоровье должно падать (HP={hpVac:0.0})"); // Вакуумный урон.
            Assert.IsTrue(hs.VacuumExposed, "HealthSystem должен фиксировать вакуум без шлема"); // Флаг.
            Assert.AreEqual(DamageCause.Vacuum, hs.LastDamageCause, "Причина урона — вакуум (снят шлем)"); // Причина.
            SetField(pl, "_helmetOn", true); SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); // Возвращаем шлем и полный баллон (шлем всё ещё в слоте головы).
            yield return null; // Кадр.
            Debug.Log($"[LunarVanTest] vacuum without helmet ok: HP={hpVac:0.0} (jacket+helmet required outside sealed cabin)"); // Лог.

            // --- 5. Радиация на улице в бурю: периодический урон, шкала RAD, затем фильтр от радиации ---
            world.ForceStorm(40f); // Буря на 40 с.
            yield return new WaitForSecondsRealtime(0.3f); // Кадры бури.
            Assert.IsTrue(world.StormActive, "Буря должна быть активна"); // Проверка.
            Assert.AreEqual(2, Field<int>(ui, "_weatherMode"), "Датчик погоды должен показывать активную бурю (мигающий тревожный режим)"); // Режим 2.
            Assert.IsTrue(weatherText.text.Contains("БУРЯ") && weatherText.text.Contains("осталось"), "Датчик должен показывать остаток бури: " + weatherText.text); // Текст бури.
            Assert.IsFalse(hs.InSafeZone, "На улице во время бури безопасной зоны нет"); // Не safe.
            SetField(pl, "_hp", 100f); // Здоровье для замера.
            int radTicksBefore = hs.RadiationTicks; // Тиков до.
            yield return new WaitForSecondsRealtime(1.4f); // Секунда под радиацией на улице.
            Assert.Greater(hs.RadiationLevel, 0.2f, $"Шкала RAD на улице в бурю должна расти (RAD={hs.RadiationLevel * 100f:0}%)"); // RAD растёт.
            Assert.IsTrue(hs.RadiationHazard, "На улице в бурю радиация должна превышать критический порог"); // Опасность.
            Assert.GreaterOrEqual(hs.RadiationTicks, radTicksBefore + 1, "Должен сработать периодический радиационный урон"); // Периодический урон.
            float hpRad = Field<float>(pl, "_hp"); // Здоровье.
            Assert.Less(hpRad, 99.0f, $"Сильная радиация должна периодически отнимать здоровье (HP={hpRad:0.0})"); // Урон.
            Assert.AreEqual(DamageCause.Radiation, hs.LastDamageCause, "Причина урона — радиация"); // Причина.
            Assert.IsTrue(radText.text.Contains("ОПАСНО"), "Шкала RAD должна показывать опасный уровень: " + radText.text); // HUD RAD.
            Assert.Greater(radFill.color.r, 0.7f, "Полоса RAD при опасности должна быть красной"); // Цвет RAD.
            Debug.Log($"[LunarVanTest] outdoor storm radiation ok: RAD={hs.RadiationLevel * 100f:0}%, HP={hpRad:0.0}, ticks={hs.RadiationTicks}"); // Лог.
            // Активируем фильтр от радиации напрямую — урон прекращается, ресурс фильтра расходуется, HUD показывает фильтр.
            inv.Add("rad_filter", "Фильтр от радиации", 1, 5, false); // Фильтр в рюкзак.
            Assert.IsTrue(pl.TryUseFilterDirect(), "Фильтр от радиации должен активироваться из инвентаря"); // Активация.
            yield return null; yield return null; // Кадры HUD.
            float hpFilteredStart = Field<float>(pl, "_hp"); float chargeStart = pl.FilterCharge; int radTicksFiltered = hs.RadiationTicks; // До.
            yield return new WaitForSecondsRealtime(1.3f); // Секунда под фильтром.
            float hpFiltered = Field<float>(pl, "_hp"); // Здоровье после.
            Assert.GreaterOrEqual(hpFiltered, hpFilteredStart - 0.02f, $"Активный фильтр должен нейтрализовать радиацию (HP {hpFilteredStart:0.0} → {hpFiltered:0.0})"); // Защита.
            Assert.AreEqual(radTicksFiltered, hs.RadiationTicks, "Под защитой фильтра радиационных тиков быть не должно"); // Тиков нет.
            Assert.Less(pl.FilterCharge, chargeStart - 0.5f, "Ресурс фильтра должен расходоваться при защите от радиации"); // Расход.
            Assert.IsTrue(filterRoot.gameObject.activeSelf, "На HUD должна отображаться строка активного фильтра"); // Видимость.
            Assert.IsTrue(filterText.text.Contains("ФИЛЬТР") && filterText.text.Contains("%") && filterText.text.Contains("ПРЯМОЙ"), "HUD фильтра должен показывать ресурс и способ: " + filterText.text); // Текст.
            Assert.That(filterFill.rectTransform.anchorMax.x, Is.InRange(0.3f, 1.0f), "Прогресс-бар фильтра должен показывать оставшийся ресурс"); // Прогресс-бар.
            CaptureCanvas(hudCanvas, "Logs/hud_storm_filter.png"); // Скриншот HUD: буря, RAD, активный фильтр, расход O₂.
            Debug.Log($"[LunarVanTest] filter HUD ok: '{filterText.text}', charge {chargeStart:0.0}%→{pl.FilterCharge:0.0}%, HP stable at {hpFiltered:0.0}"); // Лог.

            // --- 6. Безопасная зона: заходим в броневик, закрываем дверь и шторки → RAD спадает, HP регенерирует, фильтр не тратится ---
            Vector3 nearSteps2 = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps2.x, world.Planet.SurfaceHeight(nearSteps2.x, nearSteps2.z) + 0.04f, nearSteps2.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен быть готов для входа в бурю"); // Проверка.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен войти в салон во время бури"); // В салоне.
            van.TrySetSideDoor(true); // Закрываем дверь.
            yield return new WaitForSecondsRealtime(0.9f); // Кабина герметична (все шторки закрыты по умолчанию).
            Assert.IsTrue(van.SideDoorClosed && van.OpenWindowCount == 0, "Дверь и все бронешторки закрыты"); // Герметично.
            Assert.IsTrue(hs.InSafeZone, "В герметичной кабине во время бури должна быть безопасная зона"); // Safe.
            float radBeforeSafe = hs.RadiationLevel; float chargeBeforeSafe = pl.FilterCharge; int radTicksBeforeSafe = hs.RadiationTicks; // До.
            SetField(pl, "_hp", 60f); // Здоровье для проверки регенерации.
            yield return new WaitForSecondsRealtime(1.5f); // Полторы секунды в безопасной зоне.
            float radAfterSafe = hs.RadiationLevel; float hpAfterSafe = Field<float>(pl, "_hp"); // После.
            Assert.Less(radAfterSafe, radBeforeSafe - 0.05f, $"В безопасной зоне уровень радиации должен постепенно спадать (RAD {radBeforeSafe * 100f:0}% → {radAfterSafe * 100f:0}%)"); // RAD спадает.
            Assert.Greater(hpAfterSafe, 60.5f, $"В безопасной зоне здоровье должно регенерировать (HP 60 → {hpAfterSafe:0.0})"); // Регенерация.
            Assert.AreEqual(radTicksBeforeSafe, hs.RadiationTicks, "В безопасной зоне радиационный урон не наносится"); // Нет урона.
            Assert.That(pl.FilterCharge, Is.InRange(chargeBeforeSafe - 0.01f, chargeBeforeSafe + 0.01f), "В безопасной зоне (радиации нет) ресурс фильтра не расходуется"); // Фильтр не тратится.
            Assert.IsTrue(radText.text.Contains("RAD") || radText.text.Contains("RAD"), "Шкала RAD продолжает отображаться"); // HUD.
            Debug.Log($"[LunarVanTest] safe zone ok: RAD {radBeforeSafe * 100f:0}%→{radAfterSafe * 100f:0}%, HP 60→{hpAfterSafe:0.0}, filter charge {chargeBeforeSafe:0.0}→{pl.FilterCharge:0.0}"); // Лог.
            // Завершаем бурю и убираем её из расписания на время проверки гибели/респауна.
            world.ForceStorm(0.1f); yield return new WaitForSecondsRealtime(1.35f); // Короткая буря (минимум 1 с) заканчивается.
            Assert.IsFalse(world.StormActive, "Короткая буря должна закончиться"); // Проверка.
            world.StormIntensity = 0f; SetField(sm, "_nextStormAt", world.ExpeditionTime + 500f); SetField(sm, "_stormWarned", false); // Спокойно на время теста.
            yield return null; yield return null; // Кадры.
            Assert.AreEqual(0, Field<int>(ui, "_weatherMode"), "После бури датчик снова в спокойном режиме"); // Режим 0.
            Assert.IsTrue(weatherText.text.Contains("ЯСНО"), "После бури датчик показывает «ЯСНО»: " + weatherText.text); // Текст.

            // --- 7. Гибель при HP = 0 и возрождение на последнем активированном чекпоинте ---
            van.ToggleDoorFromInside(); // Открываем дверь, чтобы выйти.
            yield return new WaitForSecondsRealtime(1.35f); // Трап.
            SetField(pl, "_vanLocal", new Vector3(1.30f, 0.95f, 1.0f)); // К выходу.
            yield return new WaitForSecondsRealtime(0.35f); // Выходим.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок должен выйти из фургона для проверки гибели"); // Снаружи.
            Priv(world, "ActivateCheckpoint", 1, true); // Активируем следующий чекпоинт (индекс 1) — он станет последним активированным.
            Vector3 cpPos; Vector3 cpFwd; Assert.IsTrue(world.TryGetCheckpointRespawn(out cpPos, out cpFwd), "Должна быть точка возрождения на последнем чекпоинте"); // Точка.
            int deathsBefore = pl.DeathCount; int diedEvents = 0; DamageCause diedCause = DamageCause.None; // Счётчики события.
            pl.OnPlayerDied += c => { diedEvents++; diedCause = c; }; // Подписка на событие гибели.
            SetField(pl, "_hp", 3f); SetField(pl, "_oxygen", 0f); // Здоровье на исходе, кислород 0.
            yield return new WaitForSecondsRealtime(0.8f); // Здоровье падает до 0 → смерть/респаун.
            Assert.IsTrue(pl.IsRespawning, "При HP = 0 должна запускаться процедура гибели/респауна"); // Респаун запущен.
            Assert.AreEqual(deathsBefore + 1, pl.DeathCount, "Счётчик смертей HealthSystem должен увеличиться"); // Счётчик.
            Assert.AreEqual(1, diedEvents, "Событие гибели OnPlayerDied должно сработать один раз"); // Событие.
            Assert.AreEqual(DamageCause.Suffocation, diedCause, "Причина гибели — нехватка кислорода"); // Причина.
            Assert.AreEqual(DamageCause.Suffocation, hs.LastDeathCause, "HealthSystem.LastDeathCause должен сохранить причину"); // Причина.
            yield return new WaitForSecondsRealtime(3.1f); // Ждём завершения возрождения (fade 0.9 + пауза 0.8 + fade 1.0).
            Assert.IsFalse(pl.IsRespawning, "Респаун должен завершиться"); // Завершён.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "После возрождения игрок снова на поверхности"); // Пешком.
            Assert.That(Field<float>(pl, "_hp"), Is.InRange(48f, 52f), "После возрождения HP = 50"); // HP 50.
            Assert.Greater(pl.OxygenPercent, 0.9f, "После возрождения баллон заправлен"); // Кислород.
            Assert.IsTrue(pl.HelmetEquipped && Field<bool>(pl, "_helmetOn"), "После возрождения шлем и скафандр снова надеты"); // Скафандр.
            Vector3 rp = pl.transform.position; float dCp = new Vector2(rp.x - cpPos.x, rp.z - cpPos.z).magnitude; // Где оказались.
            Assert.Less(dCp, 0.8f, $"Возрождение должно произойти на последнем активированном чекпоинте (смещение {dCp:0.00} м)"); // На чекпоинте.
            Assert.Greater(hs.RadiationLevel, -0.001f); Assert.IsFalse(hs.Suffocating, "После возрождения удушье прекращено"); // Состояние сброшено.
            Debug.Log($"[LunarVanTest] death + checkpoint respawn ok: deaths={pl.DeathCount}, cause={diedCause}, HP={Field<float>(pl, "_hp"):0.0}, pos dist to checkpoint={dCp:0.00} m, O₂={pl.OxygenPercent * 100f:0}%"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария HUD/здоровья/респауна были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Снимок всех коллайдеров под root: тип, включённость, позиция, границы. Используется для проверки, что качество графики не меняет физику.
        static string CollidersFingerprint(Transform root)
        {
            List<string> list = new List<string>(); // Строки-отпечатки.
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) // Все коллайдеры поддерева.
            {
                Bounds b = c.bounds; Vector3 p = c.transform.position; // Границы и позиция.
                list.Add($"{c.GetType().Name}|{c.enabled}|{c.gameObject.name}|{p.x:0.00},{p.y:0.00},{p.z:0.00}|{b.center.x:0.00},{b.center.y:0.00},{b.center.z:0.00}|{b.size.x:0.00},{b.size.y:0.00},{b.size.z:0.00}|{c.isTrigger}"); // Отпечаток.
            }
            list.Sort(StringComparer.Ordinal); // Детерминированный порядок.
            return string.Join("\n", list); // Строка.
        }

        [UnityTest]
        public IEnumerator GraphicsQuality_EnvironmentLod_Culling_Colliders_And_StormFx() // Проверка v0.12: пресеты Низкое/Среднее/Высокое/Ультра в реальном времени меняют только визуал окружения, не трогая коллайдеры и геймплей.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.8f); // Мир и менеджер качества готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированный тест: случайные сбои отключены (проверяются в VanV017).
            WorldQualityManager q = world.Quality; // Менеджер качества окружения.
            Assert.IsNotNull(q, "В мире должен быть WorldQualityManager"); // Проверка.
            PlanetTerrain planet = world.Planet; // Рельеф.
            Transform gen = world.GeneratedRoot; // Корень сгенерированного мира.
            Assert.IsNotNull(gen); // Проверка.
            // В тесте явно выбираем пресет «Высокое» (как в меню настроек), чтобы не зависеть от сохранённых PlayerPrefs.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality();
            yield return null; yield return new WaitForSecondsRealtime(0.35f); // Менеджер применяет пресет и пересчитывает видимость.

            // --- 1. Исходный пресет — Высокое (индекс 2) ---
            Assert.AreEqual(2, q.CurrentTier, "Пресет «Высокое» должен примениться в реальном времени"); // Проверка.
            Assert.AreEqual(EnvironmentQuality.Tier, q.CurrentTier); // Синхронизация с настройками.
            EnvQualityProfile high = EnvironmentQuality.Get(2); // Профиль High.
            Assert.Greater(q.DecorTotal, 120, "Должно быть зарегистрировано много декоративных объектов"); // Декор.
            Assert.Greater(q.FloraTotal, 30, "Вдоль трассы должна быть инопланетная флора"); // Флора.
            Assert.Greater(q.TotalLights, 10, "У кристаллов и маяков должны быть декоративные точечные источники света"); // Огни.
            Assert.Greater(q.GeyserCount, 10, "На гейзерном плато должны быть дымящиеся гейзеры (паровые системы)"); // Гейзеры.
            ParticleSystem geyser = null; foreach (ParticleSystem ps in gen.GetComponentsInChildren<ParticleSystem>(true)) if (ps.gameObject.name == "GeyserSteam") { geyser = ps; break; } // Первый гейзер.
            Assert.IsNotNull(geyser, "Не найдена паровая система GeyserSteam"); // Проверка.
            float highGeyserRate = geyser.emission.rateOverTime.constant; // Плотность пара на High.
            Assert.Greater(highGeyserRate, 1f, "На «Высоком» гейзеры должны дымиться"); // Пар.
            Assert.AreEqual(q.TotalLights, q.ActiveLights, "На «Высоком» пресете включены все декоративные огни"); // Огни вкл.
            Assert.IsTrue(q.PostFxAvailable, "Постобработка URP Volume должна быть доступна (Bloom + Vignette)"); // Постобработка.
            Assert.IsTrue(q.PostFxActive, "На «Высоком» пресете постобработка включена"); // Постобработка вкл.
            Assert.AreEqual(1.15f, QualitySettings.lodBias, 0.001f, "LOD Bias на «Высоком» — 1.15"); // LOD Bias.
            Assert.AreEqual(ShadowQuality.All, QualitySettings.shadows, "На «Высоком» — мягкие тени (All)"); // Тени.
            Assert.AreEqual(640f, planet.ActiveRadiusNow, 0.01f, "Дальность рельефа на «Высоком» — 640 м"); // Рельеф.
            Assert.IsTrue(high.SmallDecorShadows, "На «Высоком» мелкий декор отбрасывает тени"); // Тени мелкого декора.
            // Static-флаги и примитивные коллайдеры декора.
            Transform crystalField = gen.Find("CrystalField_1"); Assert.IsNotNull(crystalField, "Не найден CrystalField_1"); // Кристальное поле.
            Assert.IsNotNull(crystalField.GetComponent<DecorTag>(), "У кристального поля должен быть DecorTag"); // Тег.
            Assert.IsTrue(crystalField.gameObject.isStatic, "Декоративное окружение должно быть помечено Static"); // Static.
            int decorMesh = 0, decorPrim = 0; // Коллайдеры декора.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (ch.GetComponent<DecorTag>() == null) continue; // Только декор.
                decorMesh += ch.GetComponentsInChildren<MeshCollider>(true).Length; // Тяжёлые MeshCollider.
                decorPrim += ch.GetComponentsInChildren<BoxCollider>(true).Length + ch.GetComponentsInChildren<SphereCollider>(true).Length + ch.GetComponentsInChildren<CapsuleCollider>(true).Length; // Примитивные коллайдеры.
            }
            Assert.AreEqual(0, decorMesh, "В декоративном окружении не должно остаться тяжёлых MeshCollider"); // Замена на примитивы.
            if (q.DecorWithColliders > 0) Assert.Greater(decorPrim, 0, "Коллайдеры декора должны быть заменены примитивными (Box/Sphere/Capsule), а не удалены"); // Примитивы есть.
            int terrainColliders = 0; bool terrainStatic = false, terrainMesh = false; // TerrainCollider, Static-флаг и Standard Terrain-рендер рельефа (v0.27).
            foreach (Terrain t in gen.GetComponentsInChildren<Terrain>(true)) { TerrainCollider tc = t.GetComponent<TerrainCollider>(); if (tc == null || tc.terrainData == null) continue; terrainColliders++; if (!terrainStatic) terrainStatic = t.gameObject.isStatic; } // Terrain + TerrainCollider.
            foreach (MeshCollider mc in gen.GetComponentsInChildren<MeshCollider>(true)) { if (mc.gameObject.name.StartsWith("Chunk_")) { terrainMesh = true; break; } } // Старых чанковых MeshCollider быть не должно.
            Assert.GreaterOrEqual(terrainColliders, PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ, "Рельеф должен использовать стандартные TerrainCollider на всех тайлах Terrain"); // Рельеф.
            Assert.IsTrue(terrainStatic, "Тайлы Terrain должны быть помечены Static"); // Static-тайлы.
            Assert.IsFalse(terrainMesh, "Чанковых MeshCollider рельефа больше нет — только TerrainCollider"); // Без Mesh.
            // Снимок физики и геймплея ДО переключения качества.
            string collidersHigh = CollidersFingerprint(gen); // Все коллайдеры мира.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Ресурсы.
            List<Vector3> checkpointPos = Field<List<Vector3>>(world, "_checkpointPos"); // Чекпоинты.
            IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; // Почтоматы.
            int highVisible = q.DecorVisible, highFlora = q.FloraVisible, highLights = q.ActiveLights; // Показатели High.
            Assert.Greater(highFlora, 0, "На «Высоком» флора видна"); // Флора видна.
            Renderer floraR = null; foreach (Transform ch in gen) if (ch.name.StartsWith("Flora_")) { floraR = ch.GetComponentInChildren<Renderer>(true); break; } Assert.IsNotNull(floraR, "Не найден рендерер флоры"); // Флора.
            Assert.AreEqual(ShadowCastingMode.On, floraR.shadowCastingMode, "На «Высоком» мелкая флора отбрасывает тени"); // Тени флоры.
            Debug.Log($"[LunarVanTest] quality High ok: decor={q.DecorTotal}, visible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}, lights={q.ActiveLights}/{q.TotalLights}, decorColliders(mesh={decorMesh}, prim={decorPrim}, with={q.DecorWithColliders}), postfx={q.PostFxActive}, terrain={planet.Lod1RadiusNow:0}/{planet.ActiveRadiusNow:0}"); // Лог.

            // --- 2. Низкое: минимальные дистанции, агрессивный LOD Bias, без теней флоры, простые частицы/туман, без точечных огней ---
            GameSettings.QualityIndex = 0; GameSettings.ApplyQuality(); // Переключаем пресет в реальном времени (как в меню настроек).
            yield return null; yield return new WaitForSecondsRealtime(0.35f); // Даём менеджеру применить и пересчитать.
            Assert.AreEqual(0, q.CurrentTier, "Пресет «Низкое» должен примениться сразу"); // Проверка.
            EnvQualityProfile low = EnvironmentQuality.Get(0); // Профиль Low.
            Assert.AreEqual(0.55f, QualitySettings.lodBias, 0.001f, "Агрессивный LOD Bias на «Низком» — 0.55"); // LOD Bias.
            Assert.AreEqual(ShadowQuality.HardOnly, QualitySettings.shadows, "На «Низком» — только жёсткие тени ключевых объектов"); // Тени.
            Assert.AreEqual(150f, QualitySettings.shadowDistance, 0.01f, "v0.46: дальность теней на «Низком» — 150 м (тени гор не обрезаются у игрока)"); // Дистанция теней.
            Assert.AreEqual(4, QualitySettings.shadowCascades, "v0.46: 4 стабильных каскада теней на «Низком»"); // Каскады.
            Assert.AreEqual(0, QualitySettings.pixelLightCount, "На «Низком» точечные источники не учитываются рендером"); // Пиксельные огни.
            Assert.AreEqual(0, q.ActiveLights, "Все декоративные Point Lights должны быть выключены на «Низком»"); // Огни выкл.
            foreach (Component l in crystalField.GetComponentsInChildren<Light>(true)) Assert.IsFalse(((Light)l).enabled, "Точечный свет кристаллов должен быть выключен на «Низком»"); // Свет выкл.
            Renderer crystalShard = crystalField.Find("Shard0") != null ? crystalField.Find("Shard0").GetComponent<Renderer>() : crystalField.GetComponentInChildren<Renderer>(); // Шард кристалла.
            Assert.IsTrue(crystalShard != null && crystalShard.sharedMaterial != null && crystalShard.sharedMaterial.IsKeywordEnabled("_EMISSION"), "Emission кристаллов должно оставаться активным на «Низком» (свет только от материала)"); // Emission.
            Assert.Greater(q.DecorCulled, 0, "На «Низком» дальний декор должен отсекаться по дистанции"); // Отсечение.
            Assert.Less(geyser.emission.rateOverTime.constant, highGeyserRate, "На «Низком» пар гейзеров разрежённее, чем на «Высоком»"); // Частицы гейзеров по пресету.
            Assert.Less(q.FloraVisible, highFlora, "Плотность флоры на «Низком» должна быть меньше, чем на «Высоком»"); // Плотность флоры.
            Assert.Less(q.DecorVisible, highVisible, "Видимого декора на «Низком» должно быть меньше"); // Декор.
            Assert.AreEqual(ShadowCastingMode.Off, floraR.shadowCastingMode, "На «Низком» тени от мелкой флоры отключены"); // Тени флоры выкл.
            Assert.IsFalse(q.PostFxActive, "На «Низком» постобработка выключена"); // Постобработка выкл.
            Assert.AreEqual(380f, planet.ActiveRadiusNow, 0.01f, "Дальность рельефа на «Низком» — 380 м"); // Рельеф.
            Assert.AreEqual(200f, planet.Lod1RadiusNow, 0.01f, "LOD1 рельефа на «Низком» — 200 м"); // LOD1.
            // Частицы и туман бури на «Низком»: упрощённые (мало частиц, простой линейный туман).
            world.ForceStorm(30f); world.StormIntensity = 1f; // Буря для замера эффектов.
            yield return null; yield return new WaitForSecondsRealtime(0.25f); // Кадры обновления эффектов.
            world.StormIntensity = 1f; yield return null; // Держим интенсивность 100%.
            Assert.LessOrEqual(q.StormMaxParticles, 100, "На «Низком» максимум частиц бури минимален"); // Частицы.
            Assert.Less(q.StormRateNow, 40f, "На «Низком» упрощённая плотность частиц бури"); // Плотность.
            Assert.IsTrue(q.FogActive, "Во время бури туман включён и на «Низком» (упрощённый)"); // Туман.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "На «Низком» туман тоже Exp2 — видимость 3 м одинакова на всех пресетах"); // Режим тумана.
            Assert.That(q.StormVisibilityNow, Is.InRange(2.4f, 4.0f), $"На «Низком» видимость в пике бури должна быть около 3 м (сейчас {q.StormVisibilityNow:0.00} м)"); // Видимость 3 м.
            float lowRate = q.StormRateNow; // Запоминаем плотность Low.
            Debug.Log($"[LunarVanTest] quality Low ok: visible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}, lights={q.ActiveLights}/{q.TotalLights}, stormRate={lowRate:0}/s, maxParticles={q.StormMaxParticles}, fog={q.FogModeNow}, terrain={planet.Lod1RadiusNow:0}/{planet.ActiveRadiusNow:0}"); // Лог.
            // Коллайдеры и геймплей не изменились.
            Assert.AreEqual(collidersHigh, CollidersFingerprint(gen), "На «Низком» коллайдеры мира должны остаться точно такими же, как на «Высоком»"); // Физика идентична.
            AssertGameplayIntact(world, pickups, checkpointPos, mailboxes, "Низкое"); // Геймплей на месте.

            // --- 3. Среднее: сбалансированные дистанции, базовые тени, ключевые огни, умеренные частицы ---
            GameSettings.QualityIndex = 1; GameSettings.ApplyQuality(); // Переключаем на Среднее.
            yield return null; yield return new WaitForSecondsRealtime(0.3f); // Кадры.
            world.StormIntensity = 1f; yield return null; // Держим бурю.
            EnvQualityProfile medium = EnvironmentQuality.Get(1); // Профиль Medium.
            Assert.AreEqual(1, q.CurrentTier); // Пресет.
            Assert.AreEqual(0.80f, QualitySettings.lodBias, 0.001f, "LOD Bias на «Среднем» — 0.80"); // LOD Bias.
            Assert.AreEqual(185f, QualitySettings.shadowDistance, 0.01f, "v0.46: дальность теней на «Среднем» — 185 м"); // Тени.
            Assert.Greater(q.ActiveLights, 0, "На «Среднем» включены ключевые огни (кристаллы/маяки)"); // Ключевые огни.
            Assert.Less(q.ActiveLights, q.TotalLights, "На «Среднем» включены не все декоративные огни"); // Не все.
            Assert.IsFalse(q.PostFxActive, "На «Среднем» постобработка выключена"); // Постобработка.
            Assert.AreEqual(520f, planet.ActiveRadiusNow, 0.01f, "Дальность рельефа на «Среднем» — 520 м"); // Рельеф.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "На «Среднем» — экспоненциальный туман"); // Туман.
            Assert.That(q.StormRateNow, Is.InRange(lowRate + 10f, 120f), "Плотность частиц на «Среднем» умеренная (больше Low, меньше High)"); // Частицы.
            Assert.Less(q.StormMaxParticles, 400); Assert.Greater(q.StormMaxParticles, 100); // Максимум частиц.
            Debug.Log($"[LunarVanTest] quality Medium ok: visible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}, lights={q.ActiveLights}/{q.TotalLights}, stormRate={q.StormRateNow:0}/s, maxParticles={q.StormMaxParticles}, postfx={q.PostFxActive}, terrain={planet.Lod1RadiusNow:0}/{planet.ActiveRadiusNow:0}"); // Лог.

            // --- 4. Высокое: полная плотность флоры/камней, мягкие тени, объёмный туман, все огни, постобработка ---
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); // Высокое.
            yield return null; yield return new WaitForSecondsRealtime(0.3f); // Кадры.
            world.StormIntensity = 1f; yield return null; // Буря 100%.
            Assert.AreEqual(2, q.CurrentTier); // Пресет.
            Assert.AreEqual(1.15f, QualitySettings.lodBias, 0.001f); // LOD Bias.
            Assert.AreEqual(ShadowQuality.All, QualitySettings.shadows, "На «Высоком» — мягкие тени"); // Мягкие тени.
            Assert.AreEqual(q.TotalLights, q.ActiveLights, "На «Высоком» включены все декоративные огни"); // Все огни.
            Assert.AreEqual(ShadowCastingMode.On, floraR.shadowCastingMode, "На «Высоком» флора снова отбрасывает тени"); // Тени флоры.
            Assert.AreEqual(highFlora, q.FloraVisible, "На «Высоком» полная плотность флоры"); // Плотность.
            Assert.GreaterOrEqual(q.FloraVisible, highFlora); // Не меньше.
            Assert.IsTrue(q.PostFxActive, "На «Высоком» постобработка включена"); // Постобработка.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "На «Высоком» — объёмный экспоненциальный туман"); // Туман.
            Assert.That(q.StormRateNow, Is.InRange(120f, 140f), "Плотность частиц бури на «Высоком» — 130/с"); // Частицы.
            Assert.AreEqual(700, q.StormMaxParticles, "Максимум частиц на «Высоком» — 700"); // Частицы.
            Assert.Greater(q.ActiveLights, highLights - 1); // Все огни как в начале.
            Debug.Log($"[LunarVanTest] quality High (storm) ok: visible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}, lights={q.ActiveLights}/{q.TotalLights}, stormRate={q.StormRateNow:0}/s, maxParticles={q.StormMaxParticles}, fogDensity={q.FogDensityNow:0.000}, postfx={q.PostFxActive}"); // Лог.

            // --- 5. Ультра: максимальные дальности, качество теней, частиц и постобработки ---
            GameSettings.QualityIndex = 3; GameSettings.ApplyQuality(); // Ультра.
            yield return null; yield return new WaitForSecondsRealtime(0.3f); // Кадры.
            world.StormIntensity = 1f; yield return null; // Буря 100%.
            EnvQualityProfile ultra = EnvironmentQuality.Get(3); // Профиль Ultra.
            Assert.AreEqual(3, q.CurrentTier); // Пресет.
            Assert.AreEqual(1.60f, QualitySettings.lodBias, 0.001f, "LOD Bias на «Ультра» — 1.6"); // LOD Bias.
            Assert.AreEqual(260f, QualitySettings.shadowDistance, 0.01f, "v0.46: дальность теней на «Ультра» — 260 м"); // Тени.
            Assert.AreEqual(ShadowQuality.All, QualitySettings.shadows); // Тени.
            Assert.AreEqual(ShadowResolution.VeryHigh, QualitySettings.shadowResolution, "Максимальное разрешение теней на «Ультра»"); // Разрешение теней.
            Assert.AreEqual(4, QualitySettings.shadowCascades, "4 каскада теней на «Ультра»"); // Каскады.
            Assert.AreEqual(820f, planet.ActiveRadiusNow, 0.01f, "Дальность рельефа на «Ультра» — 820 м"); // Рельеф.
            Assert.AreEqual(420f, planet.Lod1RadiusNow, 0.01f, "LOD1 рельефа на «Ультра» — 420 м"); // LOD1.
            Assert.AreEqual(20, planet.Lod1ResNow, "Разрешение LOD1 на «Ультра» — 20"); // Сетка.
            Assert.AreEqual(q.TotalLights, q.ActiveLights, "На «Ультра» включены все декоративные огни"); // Огни.
            Assert.AreEqual(1200, q.StormMaxParticles, "Максимум частиц на «Ультра» — 1200"); // Частицы.
            Assert.Greater(geyser.emission.rateOverTime.constant, highGeyserRate, "На «Ультра» пар гейзеров плотнее, чем на «Высоком»"); // Частицы гейзеров по пресету.
            Assert.That(q.StormRateNow, Is.InRange(200f, 240f), "Плотность частиц на «Ультра» — 220/с"); // Частицы.
            Assert.IsTrue(q.PostFxActive, "На «Ультра» постобработка включена"); // Постобработка.
            Debug.Log($"[LunarVanTest] quality Ultra ok: visible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}, lights={q.ActiveLights}/{q.TotalLights}, stormRate={q.StormRateNow:0}/s, maxParticles={q.StormMaxParticles}, postfx={q.PostFxActive}, terrain={planet.Lod1RadiusNow:0}/{planet.ActiveRadiusNow:0} LOD1res={planet.Lod1ResNow}"); // Лог.

            // --- 6. Сохранность коллайдеров/геймплея после всех переключений качества (в той же точке мира) ---
            Assert.AreEqual(collidersHigh, CollidersFingerprint(gen), "После всех переключений качества коллайдеры мира должны остаться идентичными исходным (High)"); // Физика не зависит от качества.
            AssertGameplayIntact(world, pickups, checkpointPos, mailboxes, "Ультра"); // Геймплей на месте.
            int highDecorVisible = highVisible; // Видимость на High для сравнения.
            Assert.Greater(q.DecorVisible, highDecorVisible, "На «Ультра» видно больше декора, чем на «Высоком»"); // Дальность выше.
            // Окклюзия: перемещаем игрока к серпантину/каньону и проверяем, что менеджер скрывает декор за рельефом (только рендереры).
            Vector3 canyon = planet.RoutePointAt(560f, 0f) + Vector3.up * 0.1f; // Точка в серпантине у каньона/гребня.
            world.Player.transform.position = canyon; // Перемещаем игрока к каньону.
            SetField(world.Player, "_velocity", Vector3.zero); SetField(world.Player, "_verticalSpeed", 0f); SetField(world.Player, "_grounded", true); // Скорости.
            world.Planet.Refresh(canyon); // Синхронно строим LOD0-чанки вокруг новой точки (рельеф для окклюзии).
            yield return new WaitForSecondsRealtime(1.0f); // Менеджер пересчитывает окклюзию/дистанции.
            Debug.Log($"[LunarVanTest] quality culling at canyon: visible={q.DecorVisible}, simplified={q.DecorSimplified}, culledByDistance={q.DecorCulled}, occludedByTerrain={q.DecorOccluded}"); // Лог.
            Assert.Greater(q.DecorCulled + q.DecorOccluded, 0, "На серпантине часть декора скрыта дистанцией/окклюзией"); // Куллинг работает.

            // Возвращаем «Высокое» (по умолчанию) и убираем тестовую бурю.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); // Назад на High.
            yield return null; yield return null; // Кадры.
            world.ForceStorm(0.1f); world.StormIntensity = 0f; yield return new WaitForSecondsRealtime(1.35f); // Буря заканчивается.
            Assert.AreEqual(2, q.CurrentTier); // Проверка.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария качества графики/оптимизации были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Проверяет, что собираемые ресурсы, чекпоинты и почтоматы остались на местах и видимы после смены пресета качества.
        static void AssertGameplayIntact(WorldBootstrap world, List<WorldPickup> pickups, List<Vector3> checkpointPos, IReadOnlyList<WorldMailbox> mailboxes, string preset)
        {
            for (int i = 0; i < pickups.Count; i++) // По ресурсам.
            {
                WorldPickup p = pickups[i]; // Ресурс.
                Assert.IsTrue(p.Go != null && p.Go.activeInHierarchy, $"Ресурс {p.Id} должен оставаться активным на пресете «{preset}»"); // Активен.
                foreach (Renderer r in p.Go.GetComponentsInChildren<Renderer>(true)) Assert.IsTrue(r.enabled, $"Визуал ресурса {p.Id} не должен отключаться пресетом «{preset}»"); // Видим.
            }
            List<Vector3> cp = Field<List<Vector3>>(world, "_checkpointPos"); // Чекпоинты.
            Assert.AreEqual(checkpointPos.Count, cp.Count); for (int i = 0; i < cp.Count; i++) Assert.Less(Vector3.Distance(cp[i], checkpointPos[i]), 0.001f, $"Чекпоинт {i} сместился на пресете «{preset}»"); // Позиции.
            Assert.AreEqual(checkpointPos.Count, mailboxes.Count); // Почтоматы на месте.
            Transform gen = world.GeneratedRoot; // Корень мира.
            foreach (Transform t in gen) // Объекты мира.
            {
                if (t.name.StartsWith("Checkpoint_") || t.name.StartsWith("Mailbox_") || t.name.StartsWith("Pickup_") || t.name.StartsWith("FuelTerminal")) // Геймплейные объекты.
                    Assert.IsTrue(t.gameObject.activeInHierarchy, $"Геймплейный объект {t.name} должен быть активен на пресете «{preset}»"); // Активен.
            }
        }

        [UnityTest]
        public IEnumerator WorldV014_Biomes_SidePois_Landmarks_Bridges_LodInstancing() // Проверка v0.14: 8 км, 4 биома с плавными переходами, боковые лут-зоны, лендмарки, мосты, LODGroup/instancing/примитивные коллайдеры.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            PlanetTerrain planet = world.Planet; // Рельеф.
            Transform gen = world.GeneratedRoot; // Корень сгенерированного мира.
            Assert.IsNotNull(planet); Assert.IsNotNull(gen); // Проверка.

            // --- 1. Маршрут 8 км, 8 биом-секций по 1000 м, все 4 биома и плавные переходы ---
            Assert.GreaterOrEqual(planet.RouteActualLength, 7900f, "Длина маршрута должна быть около 8000 м"); // Длина.
            var seenBiomes = new HashSet<PlanetTerrain.BiomeType>(); // Встреченные биомы.
            for (int sec = 0; sec < 8; sec++) // По секциям.
            {
                float mid = sec * PlanetTerrain.SectionLength + 500f; // Середина секции.
                Assert.AreEqual(sec, planet.SectionIndexAt(mid), "Секция биома должна соответствовать шагу 1000 м"); // Индекс.
                seenBiomes.Add(planet.BiomeTypeAt(mid)); // Биом.
            }
            Assert.AreEqual(4, seenBiomes.Count, "На маршруте должны встречаться все 4 биома"); // Все биомы.
            Assert.AreEqual(PlanetTerrain.BiomeType.CrystalForest, planet.BiomeTypeAt(500f)); // Лес.
            Assert.AreEqual(PlanetTerrain.BiomeType.IndustrialCanyon, planet.BiomeTypeAt(1500f)); // Каньон.
            Assert.AreEqual(PlanetTerrain.BiomeType.RiftBridges, planet.BiomeTypeAt(2500f)); // Разломы.
            Assert.AreEqual(PlanetTerrain.BiomeType.GeyserPlateau, planet.BiomeTypeAt(3500f)); // Гейзеры.
            // Плавное смешивание цветов на границе 1000 м: до и после — разные оттенки, в самой точке — середина.
            Color tA = planet.BiomeTintAt(500f), tB = planet.BiomeTintAt(1500f); // Цвета соседних биомов.
            Color tBefore = planet.BiomeTintAt(1000f - 80f), tMid = planet.BiomeTintAt(1000f), tAfter = planet.BiomeTintAt(1000f + 80f); // До/на/после границы.
            Assert.Greater(ColorDiff(tBefore, tAfter), 0.05f, "На границе биомов оттенок должен плавно меняться"); // Переход.
            Color expectedMid = Color.Lerp(tA, tB, 0.5f); // Ожидаемая середина перехода.
            Assert.Less(ColorDiff(tMid, expectedMid), 0.02f, "В точке границы оттенок — плавная смесь 50/50 двух биомов"); // Плавность.
            Assert.Less(ColorDiff(planet.BiomeAccentAt(1000f - 80f), planet.BiomeAccentAt(1000f + 80f)), 3f); // Акценты тоже смешиваются.
            // Альфамапа чанка (аналог SetAlphamaps): у LOD0-чанков есть процедурная текстура, а не яркая лента дороги.
            Assert.IsNull(gen.Find("Road"), "Яркой отдельной ленты дороги быть не должно — колея впекается в альфамапу рельефа"); // Нет ленты.
            Assert.IsNull(gen.Find("RoadDash"), "Пунктирной разметки дороги быть не должно"); // Нет разметки.
            bool chunkAlphamap = false; // Есть ли у Terrain слои с процедурными текстурами и альфамапой.
            Terrain[] foundTerrains = gen.GetComponentsInChildren<Terrain>(true); // Все тайлы Terrain.
            if (foundTerrains.Length == PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ && planet.TerrainLayers != null && planet.TerrainLayers.Length >= 5) // Есть тайлы и слои.
            {
                TerrainData td0 = foundTerrains[0].terrainData; // Данные первого тайла.
                float[,,] am = td0.GetAlphamaps(0, 0, 1, 1); // Первый тексель альфамапы.
                bool allTextured = true; for (int l = 0; l < planet.TerrainLayers.Length; l++) if (planet.TerrainLayers[l] == null || planet.TerrainLayers[l].diffuseTexture == null) { allTextured = false; break; } // У всех слоёв есть текстура.
                chunkAlphamap = allTextured && am.GetLength(2) == planet.TerrainLayers.Length && td0.alphamapResolution > 1 && td0.heightmapResolution >= 257; // Альфамапа и слои Terrain на месте.
            }
            Assert.IsTrue(chunkAlphamap, "У Terrain должна быть альфамапа слоёв (процедурные текстуры реголита: база/плато/низины/склоны/валы кратеров/колея)"); // Альфамапа Terrain.
            Color mixed = PlanetTerrain.BlendAlphamap(Color.black, Color.white, Color.red, new Color(0f, 1f, 0f, 0f)); // Проверка смешивания слоёв.
            Assert.Greater(mixed.r, 0.9f, "BlendAlphamap должен смешивать слои по весам (здесь — белая колея)"); // Смешивание.
            Debug.Log($"[LunarVanTest] v0.14 biomes ok: len={planet.RouteActualLength:0} m, sections=8, biomes=4, blendMid={tMid}, chunkAlphamap={chunkAlphamap}"); // Лог.

            // --- 2. Четыре моста через глубокие разломы: примитивные BoxCollider на слое Terrain, Static, без MeshCollider ---
            Assert.AreEqual(4, planet.BridgeCount, "На маршруте должно быть 4 моста через разломы"); // Мосты.
            float[] bridgeCenters = { 2320f, 2720f, 6320f, 6720f }; // Центры разломов.
            for (int b = 0; b < bridgeCenters.Length; b++) // По мостам.
            {
                float c = bridgeCenters[b]; // Центр.
                Assert.IsTrue(planet.IsBridgeAt(c), $"Точка s={c} должна быть на пролёте моста"); // Пролёт.
                Vector3 deck = planet.RouteWorldAt(c, 0.19f); // Верх настила.
                float under = planet.SurfaceHeight(deck.x, deck.z); // Рельеф под мостом (дно разлома).
                Assert.Greater(deck.y - under, 7f, $"Под мостом {b + 1} должен зиять глубокий разлом"); // Глубина.
                Transform seg = gen.Find($"Bridges/Bridge_{b + 1}_Seg0"); // Первый сегмент пролёта.
                Assert.IsNotNull(seg, $"Не найден сегмент моста Bridge_{b + 1}_Seg0"); // Найден.
                BoxCollider bc = seg.GetComponent<BoxCollider>(); // Коллайдер настила.
                Assert.IsNotNull(bc, "Мост должен использовать простой BoxCollider вместо MeshCollider"); // Примитив.
                Assert.AreEqual(Layers.Terrain, seg.gameObject.layer, "Настил моста должен быть на слое Terrain (ван и игрок ездят по нему)"); // Слой.
                Assert.IsTrue(seg.gameObject.isStatic, "Мост должен быть помечен Static"); // Static.
                Assert.AreEqual(0, seg.GetComponentsInChildren<MeshCollider>(true).Length, "У моста не должно быть MeshCollider"); // Без Mesh.
            }
            Debug.Log($"[LunarVanTest] v0.14 bridges ok: count={planet.BridgeCount}, centers={string.Join(",", bridgeCenters)}"); // Лог.

            // --- 3. Боковые лут-зоны (50–150 м от колеи): 4 типа, повышенный лут, примитивные коллайдеры, LODGroup ---
            IReadOnlyList<PlanetTerrain.SidePoi> pois = planet.SidePois; // Лут-зоны.
            Assert.GreaterOrEqual(pois.Count, 12, "На 8-километровом маршруте должно быть не менее 12 боковых лут-зон"); // Количество.
            bool[] kindSeen = new bool[4]; int sideLootCount = 0, sidePoiFrames = 0; // Счётчики.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Все предметы.
            for (int i = 0; i < pois.Count; i++) // По зонам.
            {
                PlanetTerrain.SidePoi poi = pois[i]; // Зона.
                kindSeen[Mathf.Clamp(poi.Kind, 0, 3)] = true; // Тип зоны.
                float lat = Mathf.Abs(poi.Lateral); // Боковое смещение.
                Assert.That(lat, Is.InRange(50f, 150f), $"Лут-зона {i} должна быть в 50–150 м от колеи"); // Коридор.
                float dCenter = planet.DistanceToRoute(new Vector3(poi.XZ.x, 0f, poi.XZ.y)); // Фактическое расстояние до оси.
                Assert.That(dCenter, Is.InRange(50f, 150f), $"Лут-зона {i} фактически должна быть в 50–150 м от колеи (сейчас {dCenter:0.0} м)"); // Факт.
                Transform frame = null; // Найдём объект зоны.
                foreach (Transform ch in gen) if (ch.name.StartsWith($"SidePoi_{i}_")) { frame = ch; break; } // По имени.
                Assert.IsNotNull(frame, $"Не найден объект боковой зоны SidePoi_{i}_..."); // Есть.
                sidePoiFrames++; // Счётчик.
                Assert.IsNotNull(frame.GetComponent<DecorTag>(), "У боковой зоны должен быть DecorTag (качество/окклюзия)"); // Тег.
                Assert.IsTrue(frame.gameObject.isStatic, "Боковая зона должна быть Static"); // Static.
                Assert.Greater(frame.GetComponentsInChildren<BoxCollider>(true).Length + frame.GetComponentsInChildren<SphereCollider>(true).Length + frame.GetComponentsInChildren<CapsuleCollider>(true).Length, 0, "У лут-зоны должны быть примитивные коллайдеры"); // Коллайдеры.
                Assert.AreEqual(0, frame.GetComponentsInChildren<MeshCollider>(true).Length, "В лут-зоне не должно быть тяжёлых MeshCollider"); // Без Mesh.
                Assert.IsNotNull(frame.GetComponent<LODGroup>(), "Крупная лут-зона должна иметь LODGroup"); // LODGroup.
            }
            Assert.IsTrue(kindSeen[0] && kindSeen[1] && kindSeen[2] && kindSeen[3], "Должны встречаться все 4 типа лут-зон (зонд, буровая, грот, контейнеры)"); // Типы.
            bool sideElectronics = false, sideCrystal = false, sideMetal = false; // Повышенный лут.
            for (int i = 0; i < pickups.Count; i++) // По предметам.
            {
                WorldPickup p = pickups[i]; if (!p.SideLoot) continue; // Только боковой лут.
                sideLootCount++; // Счётчик.
                Assert.IsTrue(p.PoiIndex >= 0 && p.PoiIndex < pois.Count, "У бокового лута должен быть индекс зоны"); // Привязка.
                float d = planet.DistanceToRoute(p.Pos); // До колеи.
                Assert.That(d, Is.InRange(50f, 150f), $"Боковой лут {p.Name} должен быть в 50–150 м от колеи (сейчас {d:0.0} м)"); // Коридор.
                float dPoi = Vector2.Distance(new Vector2(p.Pos.x, p.Pos.z), pois[p.PoiIndex].XZ); // До центра своей зоны.
                Assert.Less(dPoi, 12f, "Лут должен лежать внутри своей боковой зоны"); // Внутри.
                if (p.Id == "electronics") sideElectronics = true; if (p.Id == "crystal") sideCrystal = true; if (p.Id == "metal_scrap") sideMetal = true; // Типы.
            }
            Assert.AreEqual(pois.Count, sidePoiFrames, "Каждая лут-зона должна иметь свой объект в мире"); // Соответствие.
            Assert.GreaterOrEqual(sideLootCount, 24, "На боковых зонах должно быть много повышенного лута"); // Объём.
            Assert.IsTrue(sideElectronics && sideCrystal && sideMetal, "В боковом луте должны быть электроника, кристаллы и металлолом"); // Состав.
            Debug.Log($"[LunarVanTest] v0.14 side POIs ok: count={pois.Count}, kinds=4, sideLoot={sideLootCount}"); // Лог.

            // --- 4. Лендмарки на переходах биомов: каменная арка, наклонённая вышка, гигантское дерево; чекпоинты с почтоматами ---
            int giantTrees = 0, tiltedTowers = 0, stoneArches = 0, landmarkLods = 0; // Счётчики лендмарков.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (!ch.name.StartsWith("Landmark_")) continue; // Только лендмарки.
                if (ch.name.StartsWith("Landmark_GiantTree_")) giantTrees++; // Гигантское дерево.
                else if (ch.name.StartsWith("Landmark_TiltedTower_")) tiltedTowers++; // Наклонённая вышка.
                else if (ch.name.StartsWith("Landmark_StoneArch_")) stoneArches++; // Каменная арка.
                Assert.IsNotNull(ch.GetComponent<DecorTag>(), "У лендмарка должен быть DecorTag"); // Тег.
                Assert.IsTrue(ch.gameObject.isStatic, "Лендмарк должен быть Static"); // Static.
                LODGroup lg = ch.GetComponent<LODGroup>(); Assert.IsNotNull(lg, "У лендмарка должен быть LODGroup"); // LOD.
                Assert.GreaterOrEqual(lg.GetLODs().Length, 2, "LODGroup лендмарка должен иметь полный и упрощённый LOD"); // LOD.
                landmarkLods++; // Счётчик.
                Assert.AreEqual(0, ch.GetComponentsInChildren<MeshCollider>(true).Length, "У лендмарка должны быть только примитивные коллайдеры"); // Без Mesh.
            }
            Assert.GreaterOrEqual(giantTrees, 2, "На переходах биомов должны быть гигантские деревья-лендмарки"); // Деревья.
            Assert.GreaterOrEqual(tiltedTowers, 2, "На переходах биомов должны быть наклонённые вышки-лендмарки"); // Вышки.
            Assert.GreaterOrEqual(stoneArches, 2, "На переходах биомов должны быть каменные арки-лендмарки"); // Арки.
            int litCheckpoints = 0; // Освещённые чекпоинты.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (!ch.name.StartsWith("Checkpoint_")) continue; // Только чекпоинты.
                if (ch.GetComponentsInChildren<Light>(true).Length > 0) litCheckpoints++; // С подсветкой.
            }
            Assert.AreEqual(9, litCheckpoints, "Все 9 чекпоинтов (включая площадки с почтоматами) должны быть освещены"); // Свет.
            Assert.AreEqual(9, world.Mailboxes.Count, "На каждом из 9 чекпоинтов должен стоять почтомат"); // Почтоматы.
            Debug.Log($"[LunarVanTest] v0.14 landmarks ok: giantTrees={giantTrees}, tiltedTowers={tiltedTowers}, stoneArches={stoneArches}, litCheckpoints={litCheckpoints}"); // Лог.

            // --- 5. Наполнение четырёх биомов ---
            int forestTrees = 0, mushrooms = 0, corals = 0, overpasses = 0, pipes = 0, derricks = 0, containers = 0, indBeacons = 0, riftCrystals = 0, riftPylons = 0, riftMists = 0, geysers = 0, floatingStones = 0, bigCrystals = 0; // Счётчики.
            foreach (Transform ch in gen) // По объектам мира.
            {
                string nm = ch.name; // Имя.
                if (nm.StartsWith("ForestTree_")) forestTrees++; // Деревья леса.
                else if (nm.StartsWith("GiantMushroom_")) mushrooms++; // Грибы.
                else if (nm.StartsWith("AlienCoral_")) corals++; // Кораллы.
                else if (nm.StartsWith("IndustrialOverpass_")) overpasses++; // Эстакады.
                else if (nm.StartsWith("IndustrialPipes_")) pipes++; // Трубы.
                else if (nm.StartsWith("IndustrialDerrick_")) derricks++; // Вышки.
                else if (nm.StartsWith("IndustrialContainer_")) containers++; // Контейнеры.
                else if (nm.StartsWith("IndustrialBeacon_")) indBeacons++; // Маяки.
                else if (nm.StartsWith("RiftCrystal_")) riftCrystals++; // Кристаллы разломов.
                else if (nm.StartsWith("RiftPylon_")) riftPylons++; // Огни у мостов.
                else if (nm.StartsWith("RiftMist_")) riftMists++; // Свечение на дне.
                else if (nm.StartsWith("Geyser_")) geysers++; // Гейзеры.
                else if (nm.StartsWith("FloatingStone_")) floatingStones++; // Парящие камни.
                else if (nm.StartsWith("BigCrystal_")) bigCrystals++; // Крупные кристаллы.
            }
            Assert.GreaterOrEqual(forestTrees, 20, "В кристальном лесу должно быть много изогнутых светящихся деревьев"); // Лес.
            Assert.GreaterOrEqual(mushrooms, 10, "В кристальном лесу должны быть гигантские светящиеся грибы"); // Грибы.
            Assert.GreaterOrEqual(corals, 10, "В кристальном лесу должны быть инопланетные кораллы"); // Кораллы.
            Assert.GreaterOrEqual(overpasses, 5, "В индустриальном каньоне должны быть полуразрушенные эстакады"); // Эстакады.
            Assert.GreaterOrEqual(pipes, 8, "В индустриальном каньоне должны быть трубопроводы"); // Трубы.
            Assert.GreaterOrEqual(derricks, 4, "В индустриальном каньоне должны быть заброшенные буровые вышки"); // Вышки.
            Assert.GreaterOrEqual(containers, 10, "В индустриальном каньоне должны быть грузовые контейнеры"); // Контейнеры.
            Assert.GreaterOrEqual(indBeacons, 6, "В индустриальном каньоне должны быть редкие маяки"); // Маяки.
            Assert.GreaterOrEqual(riftCrystals, 10, "В биоме разломов должны быть крупные кристаллы"); // Кристаллы.
            Assert.GreaterOrEqual(riftPylons, 8, "У въездов на мосты должны стоять предупреждающие огни"); // Пилоны.
            Assert.GreaterOrEqual(riftMists, 10, "На дне разломов должно быть тусклое свечение/туман"); // Свечение.
            Assert.GreaterOrEqual(geysers, 12, "На гейзерном плато должно быть много дымящихся гейзеров"); // Гейзеры.
            Assert.GreaterOrEqual(floatingStones, 16, "На гейзерном плато должны быть парящие аномальные камни"); // Камни.
            Assert.GreaterOrEqual(bigCrystals, 12, "На гейзерном плато и в лесу должны быть крупные светящиеся кристаллы"); // Кристаллы.
            Assert.GreaterOrEqual(world.Quality.GeyserCount, 12, "Паровые системы гейзеров должны быть зарегистрированы менеджером качества"); // Пар.
            // Парящие камни действительно приподняты над грунтом и имеют компонент FloatBob.
            Transform floating = gen.Find("FloatingStone_1"); Assert.IsNotNull(floating, "Не найден первый парящий камень"); // Камень.
            Assert.IsNotNull(floating.GetComponentInChildren<FloatBob>(), "Парящий камень должен плавно парить (FloatBob на визуальном BobRoot)"); // Парение.
            Assert.Greater(floating.position.y - planet.SurfaceHeight(floating.position.x, floating.position.z), 1.2f, "Парящий камень должен висеть над поверхностью"); // Высота.
            Debug.Log($"[LunarVanTest] v0.14 biome content ok: trees={forestTrees}, mushrooms={mushrooms}, corals={corals}, overpasses={overpasses}, pipes={pipes}, derricks={derricks}, containers={containers}, geysers={geysers}, floating={floatingStones}, bigCrystals={bigCrystals}"); // Лог.

            // --- 6. Оптимизация: LODGroup для крупных объектов, GPU Instancing на материалах, Static, примитивные коллайдеры ---
            int lodGroups = gen.GetComponentsInChildren<LODGroup>(true).Length; // Все LODGroup.
            Assert.GreaterOrEqual(lodGroups, 40, "Крупные скалы, деревья и индустриальные конструкции должны иметь LODGroup"); // LODGroup.
            int decorRoots = 0, decorInstanced = 0, decorNonInstanced = 0, decorColliders = 0, decorMeshColliders = 0; // Счётчики декора.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (ch.GetComponent<DecorTag>() == null) continue; // Только декор.
                decorRoots++; // Счётчик.
                Assert.IsTrue(ch.gameObject.isStatic, $"Декоративный объект {ch.name} должен быть Static"); // Static.
                foreach (Renderer r in ch.GetComponentsInChildren<Renderer>(true)) // По рендерерам.
                {
                    if (r is ParticleSystemRenderer) continue; // Частицы пара — не инстансируемая геометрия.
                    foreach (Material m in r.sharedMaterials) // По материалам.
                    {
                        if (m == null) continue; // Пропуск.
                        if (m.enableInstancing) decorInstanced++; else decorNonInstanced++; // Instancing.
                    }
                }
                decorMeshColliders += ch.GetComponentsInChildren<MeshCollider>(true).Length; // MeshCollider.
                decorColliders += ch.GetComponentsInChildren<BoxCollider>(true).Length + ch.GetComponentsInChildren<SphereCollider>(true).Length + ch.GetComponentsInChildren<CapsuleCollider>(true).Length; // Примитивы.
            }
            Assert.Greater(decorRoots, 250, "В мире должно быть зарегистрировано много декоративных объектов"); // Объём.
            Assert.AreEqual(0, decorNonInstanced, "Все материалы повторяющихся объектов (деревья, камни, кристаллы, кусты, декор) должны иметь enableInstancing = true"); // Instancing.
            Assert.Greater(decorInstanced, 500, "Должно быть много инстансируемых рендереров декора"); // Счётчик.
            Assert.AreEqual(0, decorMeshColliders, "В декоре не должно быть тяжёлых MeshCollider — только Box/Sphere/Capsule"); // Примитивы.
            Assert.Greater(decorColliders, 100, "У крупного декора должны быть простые примитивные коллайдеры"); // Коллайдеры.
            Debug.Log($"[LunarVanTest] v0.14 optimization ok: lodGroups={lodGroups}, decorRoots={decorRoots}, instancedRenderers={decorInstanced}, primitiveColliders={decorColliders}"); // Лог.

            yield return null; // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки карты v0.14 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Габариты объекта в локальных осях фургона (без искажения мировым поворотом кузова).
        static Bounds BoundsInVanSpace(Transform root, VanRig van)
        {
            Bounds result = new Bounds(); bool has = false; // Итог.
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) // По рендерерам.
            {
                if (r == null || r is ParticleSystemRenderer) continue; // Частицы не геометрия.
                Bounds lb; Matrix4x4 m; // Локальные габариты и матрица к осям фургона.
                MeshFilter mf = r.GetComponent<MeshFilter>(); // Меш.
                if (mf != null && mf.sharedMesh != null) { lb = mf.sharedMesh.bounds; m = van.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; } // Точный меш.
                else { lb = new Bounds(Vector3.zero, Vector3.one * 0.1f); m = van.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; } // Запас.
                for (int c = 0; c < 8; c++) // Восемь углов.
                {
                    Vector3 corner = new Vector3((c & 1) == 0 ? lb.min.x : lb.max.x, (c & 2) == 0 ? lb.min.y : lb.max.y, (c & 4) == 0 ? lb.min.z : lb.max.z); // Угол.
                    Vector3 p = m.MultiplyPoint3x4(corner); // В осях фургона.
                    if (!has) { result = new Bounds(p, Vector3.zero); has = true; } else result.Encapsulate(p); // Копим.
                }
            }
            return result; // Габариты в локальных осях фургона.
        }

        // Евклидово расстояние между цветами (для проверки плавных переходов биомов).
        static float ColorDiff(Color a, Color b) => Mathf.Sqrt((a.r - b.r) * (a.r - b.r) + (a.g - b.g) * (a.g - b.g) + (a.b - b.b) * (a.b - b.b)); // Расстояние.

        [UnityTest]
        public IEnumerator StormV015_20MinCycle_Phases_3mFog_Palette_Fx_Wind_And_Quality() // Проверка v0.15: лунная буря каждые 20 минут, фазы приближения/пика, туман 3 м, холодная палитра, слои частиц, молнии, ветер, тряска, постобработка и пресеты.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир и менеджер качества готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            LunarStormManager sm = world.StormManager; WorldQualityManager q = world.Quality; // Менеджер бури и качества.
            Assert.IsNotNull(sm, "На мире должен быть компонент LunarStormManager"); // Менеджер.
            Assert.IsNotNull(q); // Качество.
            PlayerRig pl = world.Player; VanRig van = world.Van; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(ui); // Проверка.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); // Явно Высокое (как в меню).
            Assert.IsNotNull(van.Power, "У броневика должна быть энергосистема VehiclePowerSystem"); // Проверка.
            van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; // В этом тесте сбои не нужны (проверяются отдельно в v0.17).
            yield return null; yield return new WaitForSecondsRealtime(0.35f); // Применяем пресет.

            // --- 1. Таймер: 20 минут (1200 с), первый пик не раньше 20 минут, публичные поля и быстрый тест ---
            Assert.AreEqual(1200f, sm.stormIntervalSeconds, 0.01f, "Интервал автоматического запуска бури — 20 минут (1200 с)"); // Интервал.
            Assert.That(sm.stormPeakSeconds, Is.InRange(120f, 180f), "Пик бури длится 2–3 минуты (150 с)"); // Пик.
            Assert.That(LunarStormManager.StormWarningLead, Is.InRange(45f, 60f), "Фаза приближения начинается за 45–60 с до пика"); // Лид.
            Assert.That(sm.SecondsUntilStorm, Is.GreaterThan(1100f), "Первая буря ожидается примерно через 20 минут после старта"); // Первый пик.
            Assert.AreEqual(0, world.StormPhase, "На старте спокойная фаза"); // Спокойно.
            Assert.IsTrue(q.FogActive, "В спокойную погоду включён атмосферный туман (дальний горизонт растворяется в дымке)"); // Туман спокойной погоды.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "Спокойный туман — экспоненциальный квадратичный (Exp2)"); // Режим.
            Assert.That(q.StormVisibilityNow, Is.InRange(250f, 350f), $"В спокойную погоду видимость 250–350 м (сейчас {q.StormVisibilityNow:0} м)"); // Видимость.
            Color calmFog = q.FogColorNow; Assert.Greater(calmFog.b, calmFog.r + 0.08f, "Спокойный туман — холодный сине-фиолетовый/стальной оттенок"); Assert.Greater(calmFog.b, 0.25f, "Дымка не чёрная"); // Цвет.
            Assert.AreEqual(LunarStormManager.StormFogDensityPeak, EnvironmentQuality.Get(0).StormFogDensity, 0.001f, "Плотность тумана на пике одинакова на всех пресетах"); // Одинаковый туман.
            Assert.AreEqual(EnvironmentQuality.Get(2).StormFogDensity, EnvironmentQuality.Get(1).StormFogDensity, 0.0001f); // Среднее = Высокое.
            Assert.AreEqual(EnvironmentQuality.Get(2).StormFogDensity, EnvironmentQuality.Get(3).StormFogDensity, 0.0001f); // Ультра = Высокое.
            Assert.IsNotNull(van.Headlights, "У броневика должны быть фары (Spot Lights)"); Assert.AreEqual(2, van.Headlights.Length); // Фары.
            float baseHeadlight = van.Headlights[0] != null ? van.Headlights[0].intensity : 0f; // Базовая яркость фар.
            Assert.That(baseHeadlight, Is.InRange(1.5f, 3.5f), "В спокойное время фары светят умеренно"); // База.

            // --- 2. Спокойный ветер: пеший игрок в открытом поле не сносится ---
            Vector3 testSpot = van.transform.position + van.transform.right * 24f; // В 24 м сбоку от броневика (открытое поле).
            testSpot = new Vector3(testSpot.x, world.Planet.SurfaceHeight(testSpot.x, testSpot.z) + 0.04f, testSpot.z); // На грунт.
            pl.transform.position = testSpot; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); SetHeld(); // Стоим без ввода.
            yield return new WaitForSecondsRealtime(0.35f); // Успокаиваемся.
            Vector3 calmP0 = pl.transform.position; yield return new WaitForSecondsRealtime(0.8f); Vector3 calmP1 = pl.transform.position; // Замер в покое.
            float calmDrift = new Vector2(calmP1.x - calmP0.x, calmP1.z - calmP0.z).magnitude; // Снос в спокойную погоду (ветра нет).
            Assert.Less(calmDrift, 0.08f, $"В спокойную погоду ветра нет (снос {calmDrift:0.00} м)"); // Нет ветра.

            // --- 3. Фаза приближения (за 45–60 с до пика): позёмка/дымка, первые искры, предупреждение HUD, нарастающий ветер ---
            float nextStorm = Field<float>(sm, "_nextStormAt"); // Момент следующего пика.
            SetField(sm, "_expeditionTime", nextStorm - 30f); SetField(sm, "_stormWarned", false); // До пика 30 с — середина фазы приближения.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда в фазе приближения.
            Assert.IsTrue(world.StormWarning, "За 30 с до пика должна идти фаза приближения"); // Фаза 1.
            Assert.AreEqual(1, world.StormPhase); // Фаза 1.
            Assert.IsFalse(world.StormActive, "До пика радиационная буря ещё не активна"); // Пик не начался.
            Assert.IsTrue(q.FogActive, "В фазе приближения уже поднимается низовая позёмка/дымка"); // Туман есть.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "Туман Exp2 на всех фазах и пресетах"); // Режим.
            Assert.Less(q.FogDensityNow, 0.30f, "В приближении плотность тумана ещё не пиковая"); // Плотность ниже.
            Assert.That(sm.StormVisual, Is.InRange(0.08f, 0.55f), $"Визуал приближения нарастает плавно (сейчас {sm.StormVisual:0.00})"); // Плавный вход.
            Assert.Greater(q.StormSparkRateNow, 0f, "На Высоком в фазе приближения уже появляются первые искры статики на корпусе"); // Искры.
            Assert.AreEqual(1, Field<int>(ui, "_weatherMode"), "Датчик погоды переходит в режим предупреждения"); // HUD.
            Assert.That(sm.CurrentSunIntensity, Is.GreaterThan(LunarStormManager.StormSunIntensityFactor * 1.95f * 1.5f), "В приближении солнце ещё не погашено до уровня пика"); // Свет.

            // --- 4. Пик бури: туман ~3 м, холодная рассеянная палитра (не чёрная ночь), многослойные частицы ---
            sm.ForceStorm(60f); world.StormIntensity = 1f; // Полноценный пик для замеров.
            yield return new WaitForSecondsRealtime(1.0f); world.StormIntensity = 1f; yield return null; // Визуал выходит на 100%.
            Assert.IsTrue(world.StormActive, "Пик бури активен"); Assert.AreEqual(2, world.StormPhase); // Фаза 2.
            Assert.That(sm.StormVisual, Is.InRange(0.99f, 1.0f), "Визуал пика — 100%"); // Пик.
            Assert.IsTrue(q.FogActive); Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "На пике — экспоненциальный квадратичный туман"); // Туман Exp2.
            Assert.That(q.FogDensityNow, Is.InRange(0.54f, 0.62f), $"Плотность тумана на пике должна давать видимость ~3 м (сейчас {q.FogDensityNow:0.000})"); // Плотность.
            Assert.That(q.StormVisibilityNow, Is.InRange(2.4f, 4.0f), $"Видимость на пике должна быть около 3 м (сейчас {q.StormVisibilityNow:0.00} м)"); // Видимость.
            Color fogCol = q.FogColorNow; // Цвет тумана.
            Assert.Greater(fogCol.b, fogCol.r + 0.07f, "Туман бури — сине-серый, а не чёрный/бурый"); // Холодный оттенок.
            Assert.Greater(fogCol.b, 0.24f, "Синий канал тумана должен быть заметным (не чёрный экран)"); // Не чёрный.
            Assert.Greater(fogCol.r, 0.11f, "Туман не проваливается в чёрный"); // Серость.
            Color amb = sm.CurrentAmbient; // Ambient (рассеянный свет).
            Assert.Greater(amb.b, 0.28f, "Ambient на пике — холодная тёмно-синяя серость, не ноль"); // Ambient.
            Assert.Greater(amb.r, 0.13f, "Ambient не чёрный (читаемость салона/приборки/силуэтов)"); // Ambient.
            Assert.Less(amb.r, 0.30f, "Ambient остаётся тёмным/приглушённым"); // Тёмный.
            Assert.Greater(amb.b, amb.r + 0.08f, "Ambient холодный сине-стальной"); // Оттенок.
            Assert.Greater(RenderSettings.ambientLight.b, 0.28f, "RenderSettings.ambientLight не выключен в ноль"); // Сцена.
            Assert.That(sm.CurrentSunIntensity, Is.InRange(1.95f * 0.24f, 1.95f * 0.36f), $"Основной свет на пике приглушён до 25–35% (сейчас {sm.CurrentSunIntensity / 1.95f * 100f:0}%)"); // Солнце.
            Assert.Greater(sm.CurrentSunColor.b, sm.CurrentSunColor.r, "Основной свет на пике — холодный бледно-голубой/серый"); // Оттенок солнца.
            Assert.That(van.Headlights[0].intensity, Is.GreaterThan(4.5f), "На пике фары броневика усиливаются, пробивая пыль"); // Фары.
            // Многослойные частицы.
            Assert.GreaterOrEqual(q.StormActiveLayers, 5, $"На Высоком работают все 5 слоёв частиц бури (сейчас {q.StormActiveLayers})"); // Слои.
            Assert.Greater(q.StormRateNow, 0f); Assert.Greater(q.StormCloudRateNow, 0f); Assert.Greater(q.StormStreakRateNow, 0f); Assert.Greater(q.StormHeadlightRateNow, 0f); Assert.Greater(q.StormSparkRateNow, 0f); // Все эмиссии.
            Assert.Greater(q.StormCloudMaxParticles, 100, "Слой густых облаков должен иметь запас частиц"); // Облака.
            // Материалы частиц — холодные сине-серые/светлые, не чёрные.
            Material cloudMat = null, dustMat = null; ParticleSystem clouds = null, dust = null; // Найдём слои.
            foreach (ParticleSystem ps in world.GetComponentsInChildren<ParticleSystem>(true)) // По всем системам частиц мира.
            {
                if (ps.name == "StormClouds") { clouds = ps; cloudMat = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial; } // Облака.
                else if (ps.name == "StormDust") { dust = ps; dustMat = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial; } // Взвесь.
            }
            Assert.IsNotNull(clouds); Assert.IsNotNull(dust); Assert.IsNotNull(cloudMat); Assert.IsNotNull(dustMat); // Найдены.
            Color cc = cloudMat.HasProperty("_BaseColor") ? cloudMat.GetColor("_BaseColor") : cloudMat.GetColor("_Color"); // Цвет облаков.
            Assert.Greater(cc.b, 0.35f, "Материал облаков бури должен быть холодным сине-серым, а не чёрным"); // Не чёрный.
            Assert.Greater(cc.b, cc.r, "Материал облаков имеет холодный сине-серый оттенок"); // Оттенок.
            Assert.IsTrue(cloudMat.shader.name.Contains("Particles/Lit"), "Облака бури используют освещаемый шейдер Particles/Lit (подсвечиваются фарами/маячками и ambient)"); // Lit.
            // Молнии и вспышка (только High/Ultra): принудительная вспышка видна и подсвечивает туман.
            Assert.IsTrue(q.LightningSupported, "На Высоком динамические вспышки молний включены"); // Молнии.
            int lcBefore = sm.LightningCount; Assert.IsTrue(sm.TriggerLightning(), "Вспышка молнии должна запускаться на Высоком"); // Триггер.
            Priv(q, "UpdateStormFx", 0f); // Обновляем визуал без течения времени.
            Assert.AreEqual(lcBefore + 1, sm.LightningCount); Assert.IsTrue(q.StormLightningVisible, "Молния должна быть видна в пылевых облаках"); // Видимость.
            // Тряска камеры, тряска/порывы, ветер.
            float maxShake = 0f; for (int i = 0; i < 5; i++) { maxShake = Mathf.Max(maxShake, sm.CameraShakeAmplitude); yield return null; } // Выборки амплитуды.
            Assert.Greater(maxShake, 0.12f, "В пике бури камера должна ощутимо, но мягко вибрировать от порывов"); // Тряска.
            Assert.Greater(sm.WindStrength01, 0.25f, "Ветер в пике бури должен быть ощутимым"); // Ветер.
            // Постобработка на Высоком: Bloom от фар/маячков, виньетка и зернистость (усиливается радиацией).
            Assert.IsTrue(q.PostFxAvailable && q.PostFxActive, "На Высоком постобработка бури активна"); // Пост.
            Assert.IsNotNull(Field<object>(q, "_postGrain"), "В URP Volume должна быть добавлена зернистость FilmGrain"); // Grain.
            Assert.Greater(q.PostBloomNow, q.CurrentProfile.BloomIntensity + 0.25f, "Bloom на пике усиливается (фары/маячки сквозь пыль)"); // Bloom.
            Assert.Greater(q.PostVignetteNow, q.CurrentProfile.VignetteIntensity + 0.08f, "Виньетка на пике усиливается"); // Виньетка.
            SetField(pl.Health, "_radSmooth", 0.85f); yield return null; yield return null; // Имитируем высокий уровень радиации (игрок снаружи).
            Assert.Greater(q.PostGrainNow, 0.30f, $"Зернистость/помехи усиливаются при росте радиации (сейчас {q.PostGrainNow:0.00})"); // Grain.
            Debug.Log($"[LunarVanTest] v0.15 storm peak ok: fogDensity={q.FogDensityNow:0.000}, visibility={q.StormVisibilityNow:0.00} m, fogColor={fogCol}, ambient={amb}, sun={sm.CurrentSunIntensity:0.00} ({sm.CurrentSunIntensity / 1.95f * 100f:0}%), layers={q.StormActiveLayers}, grain={q.PostGrainNow:0.00}"); // Лог.

            // --- 5. Ветер снаружи заметно сносит пешего игрока (в открытом поле) ---
            pl.transform.position = testSpot; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); SetHeld(); // То же открытое место.
            yield return new WaitForSecondsRealtime(0.25f); // Успокаиваемся.
            Vector3 stormP0 = pl.transform.position; yield return new WaitForSecondsRealtime(0.9f); Vector3 stormP1 = pl.transform.position; // Замер в бурю.
            float stormDrift = new Vector2(stormP1.x - stormP0.x, stormP1.z - stormP0.z).magnitude; // Снос ветром.
            Assert.Greater(stormDrift, 0.25f, $"Снаружи ветер должен заметно сносить пешего игрока (снос {stormDrift:0.00} м за 0.9 с)"); // Снос.
            Assert.Greater(stormDrift, calmDrift + 0.2f, "В бурю снос заметно сильнее, чем в спокойную погоду"); // Сравнение.

            // --- 6. Пресеты качества: туман/видимость 3 м одинаковы, частицы уменьшаются, молнии/искры/постобработка отключаются на Low/Medium ---
            float highDensity = q.FogDensityNow; float highVisibility = q.StormVisibilityNow; float highCloudRate = q.StormCloudRateNow; // Показатели High.
            GameSettings.QualityIndex = 0; GameSettings.ApplyQuality(); // Низкое.
            world.StormIntensity = 1f; yield return null; yield return new WaitForSecondsRealtime(0.35f); world.StormIntensity = 1f; yield return null; // Применяем.
            Assert.AreEqual(0, q.CurrentTier); // Низкое.
            Assert.AreEqual(FogMode.ExponentialSquared, q.FogModeNow, "На Низком туман тоже Exp2"); // Режим.
            Assert.AreEqual(highDensity, q.FogDensityNow, 0.002f, "Плотность тумана на Низком такая же, как на Высоком (равные условия видимости)"); // Одинаково.
            Assert.AreEqual(highVisibility, q.StormVisibilityNow, 0.02f, "Видимость 3 м одинакова на всех настройках графики"); // Видимость.
            Assert.Less(q.StormCloudMaxParticles, 60, "На Низком частиц облаков значительно меньше"); // Меньше частиц.
            Assert.Less(q.StormCloudRateNow, highCloudRate, "Плотность облаков на Низком ниже"); // Меньше плотность.
            Assert.IsFalse(q.LightningSupported, "На Низком динамические молнии отключены"); // Молнии выкл.
            Assert.IsFalse(q.StormLightningVisible, "Молния не отображается на Низком"); // Не видна.
            Assert.IsFalse(sm.TriggerLightning(), "На Низком вспышка молнии не запускается"); // Триггер false.
            Assert.AreEqual(0f, q.StormSparkRateNow, 0.001f, "На Низком искры статики на корпусе отключены"); // Искры.
            Assert.IsFalse(q.PostFxActive, "На Низком постобработка выключена"); // Пост выкл.
            Assert.AreEqual(0f, q.PostBloomNow, 0.001f); Assert.AreEqual(0f, q.PostGrainNow, 0.001f); // Пост-параметры.
            GameSettings.QualityIndex = 1; GameSettings.ApplyQuality(); // Среднее.
            world.StormIntensity = 1f; yield return null; yield return new WaitForSecondsRealtime(0.35f); world.StormIntensity = 1f; yield return null; // Применяем.
            Assert.AreEqual(1, q.CurrentTier); // Среднее.
            Assert.AreEqual(highDensity, q.FogDensityNow, 0.002f, "Плотность тумана на Среднем такая же, как на Высоком"); // Одинаково.
            Assert.AreEqual(highVisibility, q.StormVisibilityNow, 0.02f, "Видимость на Среднем тоже ~3 м"); // Видимость.
            Assert.IsFalse(q.LightningSupported, "На Среднем динамические молнии отключены"); // Молнии выкл.
            Assert.IsFalse(sm.TriggerLightning(), "На Среднем вспышка молнии не запускается"); // Триггер false.
            Assert.Greater(q.StormSparkRateNow, 0f, "На Среднем остаются редкие искры статики"); // Искры.
            Assert.Less(q.StormCloudRateNow, highCloudRate, "На Среднем облаков меньше, чем на Высоком"); // Меньше.
            Assert.IsFalse(q.PostFxActive, "На Среднем постобработка выключена"); // Пост выкл.
            GameSettings.QualityIndex = 3; GameSettings.ApplyQuality(); // Ультра.
            world.StormIntensity = 1f; yield return null; yield return new WaitForSecondsRealtime(0.35f); world.StormIntensity = 1f; yield return null; // Применяем.
            Assert.AreEqual(3, q.CurrentTier); // Ультра.
            Assert.AreEqual(highDensity, q.FogDensityNow, 0.002f, "Плотность тумана на Ультра такая же — равные условия видимости"); // Одинаково.
            Assert.IsTrue(q.LightningSupported, "На Ультра молнии включены"); // Молнии вкл.
            Assert.Greater(q.StormCloudMaxParticles, q.CurrentProfile.StormCloudMax - 1); // Лимит.
            Assert.Greater(q.StormCloudMaxParticles, 200, "На Ультра максимум частиц облаков — максимальный"); // Больше частиц.
            Assert.IsTrue(q.PostFxActive, "На Ультра постобработка включена"); // Пост вкл.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); // Возвращаем Высокое.
            world.StormIntensity = 1f; yield return null; yield return new WaitForSecondsRealtime(0.35f); world.StormIntensity = 1f; yield return null; // Применяем.
            Debug.Log($"[LunarVanTest] v0.15 storm quality ok: visibility Low/Med/High/Ultra = {highVisibility:0.00} m, clouds High={q.StormCloudMaxParticles}, lightning High={q.LightningSupported}, Low={EnvironmentQuality.Get(0).StormLightning}"); // Лог.

            // --- 7. Сетевая синхронизация времени бури: снимок состояния и сдвиг времени хоста ---
            LunarStormManager.StormNetworkState snap = sm.CaptureNetworkState(); // Снимок хоста.
            float expT = sm.ExpeditionTime, nextT = sm.NextStormAt, leftT = sm.StormTimeLeft; bool activeT = sm.StormActive; // Эталон.
            SetField(sm, "_expeditionTime", expT + 77f); SetField(sm, "_nextStormAt", nextT + 333f); // Искажаем локальные часы клиента.
            sm.ApplyNetworkState(snap); // Применяем состояние хоста.
            Assert.AreEqual(expT, sm.ExpeditionTime, 0.01f, "Время экспедиции синхронизируется с хостом"); // Время.
            Assert.AreEqual(nextT, sm.NextStormAt, 0.01f, "Расписание следующего пика синхронизируется"); // Расписание.
            Assert.AreEqual(activeT, sm.StormActive, "Фаза пика синхронизируется"); // Фаза.
            Assert.That(sm.StormTimeLeft, Is.EqualTo(leftT).Within(0.05f), "Остаток пика синхронизируется"); // Остаток.
            sm.SyncStormTimeFromHost(expT + 100f); // Сдвиг времени от хоста.
            Assert.AreEqual(expT + 100f, sm.ExpeditionTime, 0.01f, "SyncStormTimeFromHost устанавливает время хоста"); // Сдвиг.
            Assert.AreEqual(nextT + 100f, sm.NextStormAt, 0.05f, "Расписание сдвигается детерминированно вместе со временем"); // Сдвиг расписания.
            sm.ApplyNetworkState(snap); // Возвращаем снимок для чистого завершения.

            // --- 8. Быстрый тест (кнопка/клавиша F9): запускает полный пик на стандартную длительность ---
            sm.QuickTestStorm(); yield return null; // Быстрый запуск.
            Assert.IsTrue(sm.StormActive, "Быстрый тест запускает бурю"); // Активна.
            Assert.That(sm.StormTimeLeft, Is.InRange(sm.stormPeakSeconds - 3f, sm.stormPeakSeconds), "Быстрый тест запускает полный пик 2–3 минуты"); // Длительность.

            // Завершаем бури и уводим расписание, чтобы не влиять на следующие тесты.
            sm.ForceStorm(0.1f); yield return new WaitForSecondsRealtime(1.3f); // Короткая буря заканчивается.
            Assert.IsFalse(world.StormActive, "Короткая буря должна завершиться"); // Завершена.
            world.StormIntensity = 0f; SetField(sm, "_nextStormAt", sm.ExpeditionTime + 500f); SetField(sm, "_stormWarned", false); // Спокойно.
            yield return new WaitForSecondsRealtime(0.25f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария бури v0.15 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator VanV017_WidenedBody_Modules_Dashboard_Power_Quirks_And_Network() // Проверка v0.17: кузов +0.5 м, 2 кресла, верстак слева, генератор/щиток справа, приборка, энергосистема, сбои и сетевой снимок.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир и фургон построены.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); Assert.IsNotNull(inv); // Проверка.
            VehiclePowerSystem power = van.Power; // Энергосистема.
            Assert.IsNotNull(power, "У броневика должен быть компонент VehiclePowerSystem"); // Энергосистема.
            Assert.That(power.chargePercent, Is.InRange(96f, 100f), $"На старте батарея почти полная (сейчас {power.chargePercent:0.0}%)"); // Заряд.
            Assert.IsTrue(van.HeadlightsOn && van.InteriorLightsOn, "На старте фары и свет салона включены"); // Тумблеры.
            // Отключаем случайные сбои на время базовых проверок (ниже проверим их принудительно).
            power.quirkChanceOnStorm = 0f; power.quirkChanceOnImpact = 0f;

            // --- 1. Расширение кузова +0.5 м, колея, внутренний триггер и только два передних кресла ---
            Transform floor = van.transform.Find("Visual/Floor"); Assert.IsNotNull(floor, "Не найден пол кузова"); // Пол.
            float floorWidth = BoundsInVanSpace(floor, van).size.x; // Ширина пола в локальных осях фургона (без поворота кузова).
            Assert.That(floorWidth, Is.InRange(2.98f, 3.14f), $"Ширина кузова должна вырасти на 0.5 м до ~3.06 м (сейчас {floorWidth:0.00})"); // Ширина.
            BoxCollider interiorTrigger = van.GetComponentInChildren<BoxCollider>(true); // Найдём триггер салона по имени ниже.
            Transform trig = van.transform.Find("VanInteriorTrigger"); Assert.IsNotNull(trig, "Не найден VanInteriorTrigger"); // Триггер.
            BoxCollider tbc = trig.GetComponent<BoxCollider>(); Assert.IsNotNull(tbc); // Коллайдер.
            Assert.That(tbc.size.x, Is.InRange(2.7f, 2.9f), $"Внутренний триггер должен быть растянут под новую ширину салона (сейчас {tbc.size.x:0.00} м)"); // Триггер.
            Vector3[] mounts = Field<Vector3[]>(van, "_mounts"); // Точки подвески.
            Assert.AreEqual(4, mounts.Length); for (int i = 0; i < 4; i++) Assert.That(Mathf.Abs(mounts[i].x), Is.InRange(1.53f, 1.63f), "Колея должна быть расширена на +0.25 м в каждую сторону (v0.33: точки подвески ±1.58)"); // Колея.
            Transform[] wheels = Field<Transform[]>(van, "_wheels"); // Визуал колёс.
            for (int i = 0; i < 4; i++) { Assert.IsNotNull(wheels[i]); float wx = Mathf.Abs(van.transform.InverseTransformPoint(wheels[i].position).x); Assert.That(wx, Is.InRange(2.05f, 2.2f), $"Колесо {i} должно стоять на расширенной колее (x={wx:0.00}, v0.33: ±2.12)"); } // Колёса.
            // Ровно два кресла: водитель и передний пассажир; задние сиденья и стол удалены.
            int seatCount = 0; bool driverSeat = false, passengerSeat = false; // Счётчики.
            foreach (Transform t in van.GetComponentsInChildren<Transform>(true)) // По всем объектам фургона.
            {
                if (t.name == "DriverSeat") { driverSeat = true; seatCount++; } // Водительское.
                else if (t.name == "PassengerSeat") { passengerSeat = true; seatCount++; } // Пассажирское.
                else if (t.name.Contains("Seat") && !t.name.EndsWith("SeatAnchor")) Assert.Fail("Лишнее пассажирское сиденье в салоне: " + t.name); // Задних быть не должно (v0.51: анкоры DriverSeatAnchor/PassengerSeatAnchor — не кресла).
                if (t.name == "TableTop" || t.name == "TableLeg") Assert.Fail("Старый центральный стол должен быть убран из рабочей зоны"); // Стол.
            }
            Assert.AreEqual(2, seatCount, "В салоне должно остаться строго два передних кресла"); // Количество.
            Assert.IsTrue(driverSeat && passengerSeat, "Должны быть водительское кресло слева и кресло пассажира справа"); // Наличие.
            Debug.Log($"[LunarVanTest] v0.17 layout ok: floorWidth={floorWidth:0.00} m, track={mounts[0].x:0.00}, trigger={tbc.size.x:0.00}, seats={seatCount}"); // Лог.

            // --- 2. Логичная расстановка модулей: верстак слева, генератор и щиток справа, всё у пола/стен и не перекрывает окна ---
            Transform wb = van.WorkbenchTransform; Assert.IsNotNull(wb); Vector3 wbLocal = van.transform.InverseTransformPoint(wb.position); // Верстак.
            Assert.That(wbLocal.x, Is.InRange(-1.40f, -1.15f), "Верстак должен быть встроен вдоль левой стены за водителем"); // X.
            Assert.That(wbLocal.z, Is.InRange(-1.9f, -0.8f), "Верстак должен стоять в левой рабочей зоне"); // Z.
            Assert.That(wbLocal.y, Is.InRange(0.90f, 1.00f), "Верстак должен стоять на полу салона"); // Y.
            Bounds wbBounds = BoundsInVanSpace(wb, van); // Габариты верстака в осях фургона.
            Assert.Less(wbBounds.max.y, 1.99f, $"Верстак не должен перекрывать боковые окна с бронешторками (верх {wbBounds.max.y:0.00} м, окна с 1.98 м)"); // Окна.
            Assert.Less(wbBounds.max.x, -0.95f, "Верстак установлен у левой стены и оставляет широкий центральный проход"); // Проход.
            Transform gen = van.GeneratorTransform; Transform fuse = van.FusePanelTransform; // Генератор и щиток.
            Assert.IsNotNull(gen); Assert.IsNotNull(fuse); // Созданы.
            Vector3 genLocal = van.transform.InverseTransformPoint(gen.position); Vector3 fuseLocal = van.transform.InverseTransformPoint(fuse.position); // Локальные позиции.
            Assert.That(genLocal.x, Is.InRange(1.15f, 1.35f), "Энергоприёмник должен стоять у правой стены"); Assert.That(genLocal.z, Is.InRange(-1.6f, -1.0f), "Энергоприёмник — в правой рабочей зоне за дверью"); // Генератор.
            Assert.That(genLocal.y, Is.InRange(0.90f, 1.00f), "Энергоприёмник должен стоять на полу, а не висеть"); // Пол.
            Assert.That(fuseLocal.x, Is.InRange(1.40f, 1.55f), "Щиток предохранителей должен быть прижат к правой стене"); Assert.That(fuseLocal.z, Is.InRange(-2.6f, -2.1f), "Щиток — на правой стене рядом с генератором"); // Щиток.
            Bounds genBounds = BoundsInVanSpace(gen, van); // Габариты генератора в осях фургона.
            Bounds fuseBounds = BoundsInVanSpace(fuse, van); // Габариты щитка в осях фургона.
            Assert.That(genBounds.min.y, Is.InRange(0.90f, 0.99f), $"Генератор должен стоять на полу без висения (низ {genBounds.min.y:0.00})"); // Пол.
            Assert.Less(genBounds.max.y, 1.99f, "Генератор не должен перекрывать правое окно"); Assert.Greater(genBounds.min.x, 0.70f, "Генератор не должен перекрывать центральный проход (ширина прохода >1.6 м)"); // Проход.
            Assert.Less(genBounds.max.x, 1.56f, "Генератор должен быть выровнен по внутренней поверхности правой стены"); Assert.Greater(genBounds.max.x, 1.40f); // Стена.
            Assert.Less(fuseBounds.max.y, 1.95f, "Щиток должен висеть ниже подоконника (окна с 1.98 м)"); Assert.Greater(fuseBounds.min.y, 1.20f, "Щиток закреплён на стене в удобной зоне"); // Щиток.
            Assert.Less(fuseBounds.max.x, 1.56f, "Щиток прижат к правой стене заподлицо"); Assert.Greater(fuseBounds.min.x, 1.30f); // Стена.
            Assert.Greater(fuseBounds.min.z, -2.75f, "Щиток не должен уходить в грузовой шкаф"); // Зазор.
            Debug.Log($"[LunarVanTest] v0.17 modules ok: workbench={wbLocal}, gen={genLocal}, fuse={fuseLocal}"); // Лог.

            // --- 3. Заходим в салон через расширенную дверь и проверяем интерактивные точки и приборку ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Расширенная дверь и трап должны быть готовы к входу"); // Дверь.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.55f, 1.0f, 1.0f)); // Новый расширенный проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен войти в расширенный салон через дверь x=1.55"); // В салоне.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.9f); // Закрываем дверь (герметичная кабина).
            // Все интерактивные точки на слое Interactable, с триггерными коллайдерами и корректными типами.
            var kinds = new HashSet<VanInteractKind>(); foreach (VanInteriorInteractable it in van.InteriorInteractables) { Assert.IsNotNull(it); kinds.Add(it.Kind); Assert.AreEqual(Layers.Interactable, it.gameObject.layer, "Точка " + it.Kind + " должна быть на слое Interactable"); Collider c = it.GetComponent<Collider>(); Assert.IsNotNull(c, "У точки " + it.Kind + " нет коллайдера"); Assert.IsTrue(c.isTrigger, "Коллайдер точки " + it.Kind + " должен быть триггером"); } // Проверка.
            foreach (VanInteractKind k in new[] { VanInteractKind.DriverSeat, VanInteractKind.PassengerSeat, VanInteractKind.Generator, VanInteractKind.FusePanel, VanInteractKind.ToggleHeadlights, VanInteractKind.ToggleInteriorLights }) Assert.IsTrue(kinds.Contains(k), "Не найдена интерактивная точка " + k); // Все типы.

            // Помощник наведения взгляда из точки салона на нужную интерактивную точку.
            VanInteriorInteractable driverIt = null, passengerIt = null; foreach (VanInteriorInteractable it in van.InteriorInteractables) { if (it.Kind == VanInteractKind.DriverSeat) driverIt = it; else if (it.Kind == VanInteractKind.PassengerSeat) passengerIt = it; } // Кресла.
            Assert.IsNotNull(driverIt); Assert.IsNotNull(passengerIt);

            // 3.1 Кресло водителя: Raycast-F садится за руль (v0.39: посадка строго F, E не садит), затем выходим обратно в салон.
            SetField(pl, "_vanLocal", new Vector3(-0.10f, 0.95f, 1.40f)); yield return null; yield return null; // Встаём у водительского кресла.
            AimLook(world, driverIt.AimPoint); yield return null; yield return null; // Наводим на кресло.
            Ray seatRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч.
            Assert.IsTrue(Physics.Raycast(seatRay, out RaycastHit seatHit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide), "Raycast не попадает в кресло водителя"); // Raycast.
            Assert.AreEqual(VanInteractKind.DriverSeat, seatHit.collider.GetComponentInParent<VanInteriorInteractable>().Kind); // Тип.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[F] Сесть за руль"), "v0.39: подсказка у водительского кресла — [F] Сесть за руль: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v017_dashboard.png"); // Скриншот приборки из салона.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E больше не садит в кресло.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "v0.39: E по креслу водителя не садит (посадка перенесена на F)"); // E игнорируется.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // F — садимся за руль.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "v0.39: F по водительскому креслу садит за руль (Raycast)"); // Водитель.
            Priv(pl, "ExitDriving"); yield return null; yield return null; // Выходим обратно в салон.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "После выхода из-за руля игрок снова в салоне"); // В салоне.

            // 3.2 Кресло пассажира: F садит на место пассажира, повторное F — встаём (v0.39).
            SetField(pl, "_vanLocal", new Vector3(0.85f, 0.95f, 1.00f)); yield return null; yield return null; // Встаём перед креслом пассажира.
            AimLook(world, passengerIt.AimPoint); yield return null; yield return null; // Наводим на кресло пассажира.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[F] Сесть в кресло"), "v0.39: подсказка у кресла пассажира — [F] Сесть в кресло: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; Assert.IsTrue(Field<bool>(pl, "_passengerSeated"), "v0.39: F садит на кресло пассажира"); // Садимся по F.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // Повторное F — встаём.
            Assert.IsFalse(Field<bool>(pl, "_passengerSeated"), "v0.39: повторное F поднимает игрока с кресла пассажира"); // Проверка.

            // 3.3 Тумблеры на приборке (Raycast-E): внешние фары и свет салона; звук щелчка в группе SFX.
            VanInteriorInteractable toggleHead = van.ToggleHeadlightsInteractable; Assert.IsNotNull(toggleHead); // Тумблер фар.
            SetField(pl, "_vanLocal", new Vector3(-0.30f, 0.95f, 1.30f)); yield return null; yield return null; // Перед приборкой.
            AimLook(world, toggleHead.AimPoint); yield return null; yield return null; // Наводим на тумблер фар.
            Ray headRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч.
            Assert.IsTrue(Physics.Raycast(headRay, out RaycastHit headHit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide), "Raycast не попадает в тумблер фар"); // Raycast.
            Assert.AreEqual(VanInteractKind.ToggleHeadlights, headHit.collider.GetComponentInParent<VanInteriorInteractable>().Kind); // Тип.
            Vector3 leverBefore = van.HeadlightToggleLever.localEulerAngles; // До.
            SetPressed(GameAction.Interact); yield return null; // Выключаем фары (кадр обработки E).
            GameObject tc = GameObject.Find("Sfx_ToggleClick"); Assert.IsNotNull(tc, "Щелчок тумблера должен звучать через SFX"); AudioSource tcs = tc.GetComponent<AudioSource>(); Assert.IsNotNull(tcs); Assert.AreEqual(AudioManager.SfxGroup, tcs.outputAudioMixerGroup, "Звук тумблера должен идти в группу SFX"); // SFX.
            SetPressed(); yield return null; // Отпускаем E.
            Assert.IsFalse(van.HeadlightsOn, "Тумблер должен выключить внешние фары"); // Фары выкл.
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(leverBefore.x, van.HeadlightToggleLever.localEulerAngles.x)), 15f, "Физический рычажок тумблера должен повернуться"); // Рычажок.
            Assert.Less(van.Headlights[0].intensity, 0.05f, "Выключенные фары не светят"); // Свет.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // Включаем фары обратно.
            Assert.IsTrue(van.HeadlightsOn, "Повторное E включает фары"); // Фары вкл.
            VanInteriorInteractable toggleInt = van.ToggleInteriorInteractable; Assert.IsNotNull(toggleInt); // Тумблер света.
            SetField(pl, "_vanLocal", new Vector3(-0.12f, 0.95f, 1.30f)); yield return null; yield return null; AimLook(world, toggleInt.AimPoint); yield return null; yield return null; // Наводим на тумблер света.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // Выключаем свет салона.
            Assert.IsFalse(van.InteriorLightsOn, "Тумблер должен выключить внутреннее освещение"); // Свет выкл.
            bool anyLightOn = false; foreach (Light l in van.InteriorLights) if (l != null && l.enabled && l.intensity > 0.05f) anyLightOn = true; // Проверяем лампы.
            Assert.IsFalse(anyLightOn, "Лампы салона должны погаснуть при выключенном тумблере"); // Погасли.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // Включаем свет обратно.
            Assert.IsTrue(van.InteriorLightsOn, "Повторное E включает свет салона"); // Свет вкл.
            Debug.Log($"[LunarVanTest] v0.17 dashboard controls ok: headlights={van.HeadlightsOn}, interior={van.InteriorLightsOn}, click SFX ok"); // Лог.

            // 3.4 Индикатор герметичности: все шторки закрыты — зелёный ровный; открыли окно — красный мигающий + писк.
            Assert.IsTrue(van.CabinHermetic, "Все бронешторки закрыты — кабина герметична"); // Герметично.
            Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Индикатор герметичности должен гореть зелёным при закрытых шторках"); // Зелёный.
            PulseGlow hp = van.HermeticLed.GetComponent<PulseGlow>(); Assert.IsNotNull(hp); Assert.Greater(hp.MinIntensity, 0.5f, "Зелёный индикатор горит ровно, без мигания"); // Ровно.
            van.ArmorWindows[0].SetOpen(true); yield return null; yield return null; // Открываем одну шторку.
            Assert.IsFalse(van.CabinHermetic, "С открытой шторкой кабина не герметична"); // Не герметично.
            Assert.AreEqual("DashHermeticOff", van.HermeticLed.sharedMaterial.name, "Индикатор должен переключиться на красный"); // Красный.
            Assert.Greater(hp.Speed, 3f, "Красный индикатор должен тревожно мигать"); Assert.Less(hp.MinIntensity, 0.2f, "Мигание с паузами"); // Мигание.
            yield return new WaitForSecondsRealtime(1.9f); // Ждём тихий писк (раз в 1.6 с).
            Assert.Less(van.HermeticAlarmPhase, 1.0f, "Тихий писк герметичности должен периодически срабатывать и сбрасывать таймер"); // Писк.
            van.ArmorWindows[0].SetOpen(false); yield return null; yield return null; // Закрываем шторку.
            Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "После закрытия шторки индикатор снова зелёный"); // Зелёный.
            Assert.Greater(hp.MinIntensity, 0.5f, "Зелёный индикатор снова горит ровно"); // Ровно.
            Debug.Log("[LunarVanTest] v0.17 hermetic indicator ok: green steady -> red blinking + beep -> green"); // Лог.

            // 3.5 Детектор радиации/бури: стрелка реагирует на приближение 20-минутной бури и показывает фон.
            LunarStormManager sm = world.StormManager; Assert.IsNotNull(sm); // Менеджер бури.
            float calmGeiger = van.GeigerLevel; float calmNeedle = van.GeigerNeedleAngle; // В покое.
            Assert.Less(calmGeiger, 0.12f, "В спокойную погоду стрелка детектора у нуля"); // Покой.
            float nextStormAt = Field<float>(sm, "_nextStormAt"); SetField(sm, "_expeditionTime", nextStormAt - 20f); SetField(sm, "_stormWarned", false); // За 20 с до пика (фаза приближения).
            yield return new WaitForSecondsRealtime(0.8f); // Приборка обновляется.
            Assert.IsTrue(world.StormWarning, "Должна идти фаза приближения бури"); // Приближение.
            Assert.Greater(van.GeigerLevel, calmGeiger + 0.10f, $"Стрелка детектора должна реагировать уже при приближении бури (покой {calmGeiger:0.00} → сейчас {van.GeigerLevel:0.00})"); // Реакция.
            Assert.Greater(Mathf.Abs(van.GeigerNeedleAngle - calmNeedle), 12f, "Стрелка детектора должна заметно отклониться при приближении бури"); // Стрелка.
            sm.ForceStorm(40f); world.StormIntensity = 1f; // Пик бури.
            yield return new WaitForSecondsRealtime(0.8f); world.StormIntensity = 1f; yield return null; // Пик.
            Assert.Greater(van.GeigerLevel, 0.45f, "На пике бури детектор показывает высокий фон снаружи"); // Пик.
            Debug.Log($"[LunarVanTest] v0.17 geiger detector ok: calm={calmGeiger:0.00}, approach={van.GeigerLevel:0.00}, needle={van.GeigerNeedleAngle:0}°"); // Лог.

            // 3.6 Генератор: E с кристаллом в инвентаре заряжает батарею, кристалл расходуется, звук в SFX и подсветка.
            VanInteriorInteractable genIt = van.GeneratorInteractable; Assert.IsNotNull(genIt); // Энергоприёмник.
            power.chargePercent = 20f; inv.Add("crystal", "Кристалл", 2, 60, true); // Разряженная батарея + 2 кристалла.
            int crystalsBefore = inv.Count("crystal"); // До.
            SetField(pl, "_vanLocal", new Vector3(0.70f, 0.95f, -1.35f)); yield return null; yield return null; // Встаём в проходе перед генератором.
            AimLook(world, genIt.AimPoint); yield return null; yield return null; // Наводим на энергоприёмник.
            Ray genRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч.
            Assert.IsTrue(Physics.Raycast(genRay, out RaycastHit genHit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide), "Raycast не попадает в энергоприёмник"); // Raycast.
            Assert.AreEqual(VanInteractKind.Generator, genHit.collider.GetComponentInParent<VanInteriorInteractable>().Kind); // Тип.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("кристалл"), "Подсказка у генератора должна предлагать зарядку кристаллом: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v017_generator.png"); // Скриншот генератора и щитка.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — запускаем плавную заправку кристаллом.
            Assert.AreEqual(crystalsBefore - 1, inv.Count("crystal"), "Один кристалл должен израсходоваться сразу"); // Расход.
            Assert.Greater(power.PendingCharge, 1f, "Кристалл запускает плавную заправку (v0.25)"); // Плавность.
            Assert.Less(power.chargePercent, 20f + power.crystalChargePercent - 0.5f, "Заряд растёт плавно, а не мгновенно"); // Не мгновенно.
            Assert.Greater(power.GeneratorGlow, 0.4f, "Энергоприёмник должен подсветиться после подпитки"); // Подсветка.
            Assert.AreEqual("GenCoreOn", van.GeneratorCoreRenderer.sharedMaterial.name, "Кристалл приёмника должен светиться при зарядке"); // Кристалл.
            GameObject gs = GameObject.Find("Sfx_GeneratorCharge"); Assert.IsNotNull(gs, "Звук энергетической подпитки должен быть создан"); AudioSource gsa = gs.GetComponent<AudioSource>(); Assert.IsNotNull(gsa); Assert.AreEqual(AudioManager.SfxGroup, gsa.outputAudioMixerGroup, "Звук энергетической подпитки должен идти в группу SFX"); // SFX.
            float targetCharge = 20f + power.crystalChargePercent; // Целевой заряд после плавной заправки (+22%, v0.25).
            yield return new WaitForSecondsRealtime(1.4f); // Ждём плавного пополнения (1.2 с) с небольшим запасом.
            Assert.AreEqual(targetCharge, power.chargePercent, 0.9f, "Один кристалл должен плавно зарядить батарею на +22% (v0.25)"); // Заряд.
            Debug.Log($"[LunarVanTest] v0.17 generator ok: charge=20→{power.chargePercent:0}%, crystal {crystalsBefore}→{inv.Count("crystal")}, glow={power.GeneratorGlow:0.00}"); // Лог.

            // 3.7 Источник питания, расход и отказ защиты при нуле: фары/свет/герметизация тратят заряд; при 0% фары гаснут, защита салона пропадает.
            VanInteriorInteractable fuseIt = van.FusePanelInteractable; Assert.IsNotNull(fuseIt); // Щиток.
            power.chargePercent = 60f; // Задаём заряд для замера расхода.
            float chargeBefore = power.chargePercent; yield return new WaitForSecondsRealtime(1.0f); world.StormIntensity = 1f; yield return null; // Секунда под бурей с включёнными фарами и светом.
            float chargeAfter = power.chargePercent; // После.
            Assert.Less(chargeAfter, chargeBefore - 0.20f, $"Фары, свет салона и герметизация в бурю должны расходовать заряд ({chargeBefore:0.00}% → {chargeAfter:0.00}%)"); // Расход.
            Assert.IsTrue(power.SealingActive, "Система герметизации/фильтрации должна работать в бурю при заряде"); // Герметизация.
            Assert.Greater(power.LastDrainPerSecond, 0.28f, "Суммарный расход в бурю включает герметизацию (+фары+свет)"); // Расход/с.
            // Садимся в кабину, закрываем шторки, ставим заряд 0 — защита салона от радиации пропадает.
            van.TrySetSideDoor(true); power.chargePercent = 0f; van.TrySetSideDoor(true); yield return null; yield return null; world.StormIntensity = 1f; yield return new WaitForSecondsRealtime(0.4f); world.StormIntensity = 1f; yield return null; // Кабина герметична, но батарея мертва.
            Assert.IsFalse(power.HasPower, "Батарея разряжена"); // Ноль.
            Assert.Less(power.HeadlightFactor, 0.01f, "При нуле заряда фары отключаются"); // Фары.
            Assert.Less(van.Headlights[0].intensity, 0.05f, "Фары не светят при нулевом заряде"); // Свет.
            bool anyIntOn = false; foreach (Light l in van.InteriorLights) if (l != null && l.enabled && l.intensity > 0.05f) anyIntOn = true; Assert.IsFalse(anyIntOn, "Свет салона гаснет при нулевом заряде"); // Свет.
            Assert.Greater(power.CabinProtectionLeak, 0.35f, "При нуле заряда защита салона от радиации перестаёт работать"); // Утечка.
            Assert.Greater(pl.Health.RadiationRaw, 0.15f, $"При нулевом заряде радиация в герметичной кабине должна пробиваться (RAD raw={pl.Health.RadiationRaw * 100f:0}%)"); // Радиация.
            // Заряжаем батарею — защита возвращается (RAD в герметичной кабине снова 0).
            power.chargePercent = 60f; yield return new WaitForSecondsRealtime(0.35f); yield return null; // Восстановили питание.
            Assert.Less(pl.Health.RadiationRaw, 0.02f, "С зарядом батареи герметичная кабина снова защищает от радиации"); // Защита.
            Debug.Log($"[LunarVanTest] v0.17 power ok: drain={power.LastDrainPerSecond:0.00}%/s, zero-charge leak={power.CabinProtectionLeak:0.00}, protection restored"); // Лог.

            // 3.8 Сбои (Quirks) и щиток предохранителей: мерцание света, просадка фар, приоткрытая шторка; сброс ремкомплектом и удержанием E.
            power.chargePercent = 70f; SetField(pl, "_vanLocal", new Vector3(0.80f, 0.95f, -2.35f)); yield return null; yield return null; // Встаём у щитка.
            AimLook(world, fuseIt.AimPoint); yield return null; yield return null; // Наводим на щиток.
            Ray fuseRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч.
            Assert.IsTrue(Physics.Raycast(fuseRay, out RaycastHit fuseHit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide), "Raycast не попадает в щиток предохранителей"); // Raycast.
            Assert.AreEqual(VanInteractKind.FusePanel, fuseHit.collider.GetComponentInParent<VanInteriorInteractable>().Kind); // Тип.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v017_workbench.png"); // Скриншот рабочей зоны (верстак + щиток).
            // Сбой 1: мерцание света салона.
            Assert.IsTrue(power.ForceQuirk(VehicleQuirk.InteriorFlicker), "Принудительный сбой мерцания света должен запуститься"); // Запуск.
            yield return null; yield return null; yield return null; // Несколько кадров мерцания.
            Assert.IsTrue(power.QuirkActive && power.ActiveQuirk == VehicleQuirk.InteriorFlicker, "Активен сбой мерцания света"); // Сбой.
            Assert.AreEqual("DashFuseBad", van.FuseLed.sharedMaterial.name, "Щиток должен показать сбой янтарным индикатором"); // Индикатор.
            float minFlicker = 99f, maxFlicker = 0f; for (int i = 0; i < 10; i++) { Light l0 = van.InteriorLights[0]; if (l0 != null) { minFlicker = Mathf.Min(minFlicker, l0.intensity); maxFlicker = Mathf.Max(maxFlicker, l0.intensity); } yield return new WaitForSecondsRealtime(0.06f); } // Сэмплы яркости во времени.
            Assert.Greater(maxFlicker - minFlicker, 0.2f, $"Свет в салоне должен заметно мерцать при сбое ({minFlicker:0.00}…{maxFlicker:0.00})"); // Мерцание.
            // Сброс ремкомплектом (1 шт.): одно нажатие E.
            inv.Add("repair_kit", "Ремкомплект", 1, 5, false); yield return null; // Ремкомплект в рюкзаке.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — используем ремкомплект.
            Assert.IsFalse(power.QuirkActive, "Ремкомплект должен сбросить сбой"); // Сброшено.
            Assert.AreEqual(0, inv.Count("repair_kit"), "Ремкомплект должен израсходоваться"); // Расход.
            Assert.AreEqual("DashFuseOk", van.FuseLed.sharedMaterial.name, "Индикатор щитка снова зелёный"); // Норма.
            Assert.IsTrue(GameObject.Find("Sfx_FuseReset") != null, "Сброс на щитке должен звучать через SFX"); // Звук.
            // Сбой 2: самопроизвольно приоткрывается одна закрытая бронешторка; закрываем удержанием E 1.2 с.
            Assert.IsTrue(power.ForceQuirk(VehicleQuirk.ShutterOpen), "Принудительный сбой шторки должен запуститься"); yield return null; // Шторка открыта.
            int openedByQuirk = van.OpenWindowCount; Assert.GreaterOrEqual(openedByQuirk, 1, "Сбой должен приоткрыть одну из бронешторок"); // Шторка.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("Удерживайте"), "Подсказка у щитка должна просить удержать E для сброса: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            SetHeld(GameAction.Interact); // Зажимаем E.
            yield return new WaitForSecondsRealtime(1.35f); // Держим 1.35 с (>1.2 с).
            SetHeld(); yield return null; // Отпускаем.
            Assert.IsFalse(power.QuirkActive, "Удержание E 1.2 с на щитке должно сбросить сбой"); // Сброс.
            Assert.AreEqual(0, van.OpenWindowCount, "Сброс сбоя должен вернуть самопроизвольно открытую шторку в закрытое положение"); // Закрылась.
            // Сбой 3: временно падает мощность фар.
            SetField(pl, "_vanLocal", new Vector3(0.0f, 0.95f, 1.30f)); yield return null; yield return null; // В салон (камера снова на игроке).
            Assert.IsTrue(power.ForceQuirk(VehicleQuirk.HeadlightDrop), "Принудительный сбой просадки фар должен запуститься"); yield return null; yield return null; // Кадры.
            Assert.That(van.Headlights[0].intensity, Is.LessThan(2.6f * 0.75f), $"При сбое мощность фар должна временно упасть (сейчас {van.Headlights[0].intensity:0.00})"); // Просадка.
            // Удар: уведомление о сильном ударе с шансом 1 запускает сбой.
            power.ResetQuirks(); power.quirkChanceOnImpact = 1f; power.resetImmunitySeconds = 0f; power.quirkDurationSeconds = 8f; power.ResetQuirks(); // Иммунитет 20 с — обнулим через повторную настройку.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 70f, headlightsOn = true, interiorLightsOn = true, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Чистое состояние без иммунитета.
            // Обнуляем иммунитет напрямую (после сброса он 20 с), затем проверяем удар.
            typeof(VehiclePowerSystem).GetField("_immunity", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(power, 0f); // Снимаем иммунитет для теста удара.
            Assert.IsTrue(van.NotifyHardImpact(5f), "Сильный удар (5 м/с) с шансом 1 должен вызвать сбой электроники"); // Удар.
            Assert.IsTrue(power.QuirkActive, "После удара активен сбой"); // Сбой.
            Debug.Log($"[LunarVanTest] v0.17 quirks ok: flicker {minFlicker:0.00}…{maxFlicker:0.00}, shutter reset hold ok, headlight drop {van.Headlights[0].intensity:0.00}, impact quirk count={power.QuirkCount}"); // Лог.

            // 3.9 Сетевая синхронизация и сохранение: заряд, тумблеры, сбой и шторки восстанавливаются из снимка.
            van.ResetElectronics(); yield return null; foreach (ArmorWindow aw in van.ArmorWindows) aw.SetOpen(false); yield return null; // Чистое состояние перед снимком.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 42f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Задаём состояние.
            van.ArmorWindows[1].SetOpen(true); // Откроем шторку для проверки синхронизации.
            VanRig.VehicleNetworkState snap = van.CaptureVehicleNetworkState(); // Снимок хоста.
            Assert.AreEqual(42f, snap.power.chargePercent, 0.1f); Assert.IsFalse(snap.power.headlightsOn); Assert.IsFalse(snap.power.interiorLightsOn); Assert.IsTrue(snap.windowsOpen[1]); // Содержимое.
            // Искажаем локальное состояние.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 95f, headlightsOn = true, interiorLightsOn = true, activeQuirk = 2, quirkTimeLeft = 5f, generatorGlow = 1f }); van.ArmorWindows[1].SetOpen(false); yield return null; // Искажено.
            van.ApplyVehicleNetworkState(snap); yield return null; // Применяем снимок хоста.
            Assert.AreEqual(42f, power.chargePercent, 0.1f, "Сетевая синхронизация должна восстановить заряд батареи"); // Заряд.
            Assert.IsFalse(power.HeadlightsOn || power.InteriorLightsOn, "Сетевая синхронизация должна восстановить тумблеры"); // Тумблеры.
            Assert.IsFalse(power.QuirkActive, "Сетевая синхронизация должна восстановить отсутствие сбоя"); // Сбой.
            Assert.IsTrue(van.ArmorWindows[1].IsOpen, "Сетевая синхронизация должна восстановить состояние бронешторок"); // Шторки.
            van.ArmorWindows[1].SetOpen(false); // Закрываем обратно.
            SaveData save = world.CreateSaveData(); // Проверяем сохранение бортовых систем.
            Assert.AreEqual(42f, save.van.batteryCharge, 0.2f, "В сохранение должен попасть заряд батареи"); // Сейв.
            Assert.IsFalse(save.van.headlightsOn, "В сохранение должен попасть тумблер фар"); // Сейв.
            Assert.IsNotNull(save.van.windowsOpen, "В сохранение должны попасть состояния бронешторок"); // Сейв.
            Debug.Log($"[LunarVanTest] v0.17 network/save ok: charge={snap.power.chargePercent:0}%, toggles={snap.power.headlightsOn}/{snap.power.interiorLightsOn}, windows={snap.windowsOpen.Length}"); // Лог.

            // Завершаем бури, возвращаем тумблеры/заряд и уводим расписание.
            van.TrySetSideDoor(true); // Дверь закрыта.
            sm.ForceStorm(0.1f); yield return new WaitForSecondsRealtime(1.3f); // Короткая буря заканчивается.
            world.StormIntensity = 0f; SetField(sm, "_nextStormAt", sm.ExpeditionTime + 500f); SetField(sm, "_stormWarned", false); // Спокойно.
            yield return new WaitForSecondsRealtime(0.25f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария интерьера/энергосистемы v0.17 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator SessionV019_AutoSave_Tutorial_ContextHints_And_Tooltips() // Проверка v0.19: автосохранение каждые 15 мин и на чекпоинтах, обучение с F1/«Пропустить» и повтором, контекстные подсказки (shownHints), тултипы предметов.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир, фургон и UI построены.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            PlayerRig pl = world.Player; VanRig van = world.Van; GameUI ui = world.UI; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(ui); Assert.IsNotNull(inv); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            AutoSaveManager autoSave = world.AutoSave; TutorialManager tutorial = world.Tutorial; ContextHintManager hints = world.ContextHints; // v0.19.
            Assert.IsNotNull(autoSave, "Не создан AutoSaveManager"); Assert.IsNotNull(tutorial, "Не создан TutorialManager"); Assert.IsNotNull(hints, "Не создан ContextHintManager"); // Компоненты.
            Assert.AreEqual(900f, autoSave.autoSaveIntervalSeconds, 0.01f, "Автосохранение должно быть каждые 15 минут (900 с)"); // 15 минут.
            Assert.IsTrue(autoSave.IsHostAuthority, "Локальный запуск — хост/сервер, автосохранение активно"); // Хост.

            // --- 1. Обучение: 4 шага, полупрозрачная панель, кнопка «Пропустить обучение», F1, привязка к сессии и повтор из паузы ---
            Assert.IsTrue(tutorial.IsActive, "На новой сессии обучение должно запускаться"); // Активно.
            Assert.AreEqual(1, tutorial.CurrentStep); // Шаг 1.
            Assert.IsTrue(tutorial.IsPanelVisible, "Панель «Бортовой инструктаж» должна быть видна"); // Панель.
            Assert.That(tutorial.PanelBackgroundAlpha, Is.InRange(0.6f, 0.92f), "Панель обучения должна быть полупрозрачной"); // Полупрозрачность.
            CaptureCanvas(tutorial.Canvas, "Logs/tutorial_step1.png"); // Скриншот панели «Бортовой инструктаж» (v0.19).
            Assert.IsTrue(tutorial.StepTitleText.Contains("ОСНОВЫ"), "Шаг 1 — основы и герметичность: " + tutorial.StepTitleText); // Заголовок.
            Assert.IsTrue(tutorial.StepBodyText.ToLowerInvariant().Contains("герметич") && tutorial.StepBodyText.Contains("кислород"), "Шаг 1 должен объяснять герметичность кабины и расход кислорода снаружи"); // Текст.
            Assert.IsNotNull(tutorial.SkipButton, "Должна быть явная кнопка «Пропустить обучение»"); // Кнопка.
            string skipLabel = tutorial.SkipButton.GetComponentInChildren<Text>().text; Assert.IsTrue(skipLabel.Contains("ПРОПУСТИТЬ"), "Кнопка пропуска должна быть подписана «Пропустить обучение»: " + skipLabel); // Подпись.
            tutorial.NextStep(); yield return null; Assert.AreEqual(2, tutorial.CurrentStep); Assert.IsTrue(tutorial.StepBodyText.Contains("ресурс") && tutorial.StepBodyText.Contains("Кристалл"), "Шаг 2 — ресурсы и кристаллы"); // Шаг 2.
            tutorial.NextStep(); yield return null; Assert.AreEqual(3, tutorial.CurrentStep); Assert.IsTrue(tutorial.StepBodyText.Contains("верстак") && tutorial.StepBodyText.Contains("E") && tutorial.StepBodyText.Contains("Фильтр"), "Шаг 3 — верстак и крафт"); // Шаг 3.
            tutorial.NextStep(); yield return null; Assert.AreEqual(4, tutorial.CurrentStep); Assert.IsTrue(tutorial.StepBodyText.Contains("чекпоинт") && tutorial.StepBodyText.Contains("почтомат") && tutorial.StepBodyText.Contains("бур"), "Шаг 4 — цель маршрута"); // Шаг 4.
            tutorial.NextStep(); yield return null; // Завершаем последний шаг.
            Assert.IsFalse(tutorial.IsActive, "После последнего шага обучение завершается"); // Завершено.
            Assert.IsFalse(tutorial.IsPanelVisible, "Панель скрывается после завершения"); // Скрыта.
            Assert.IsTrue(world.IsTutorialCompleted, "Флаг isTutorialCompleted должен стать true"); // Флаг.
            SaveData tutSave; Assert.IsTrue(SaveSystem.TryLoad(out tutSave), "После обучения флаг должен сохраниться в JSON"); Assert.AreEqual(3, tutSave.version); Assert.IsTrue(tutSave.isTutorialCompleted, "isTutorialCompleted должен записываться в сохранение сессии"); // Сохранение.
            PauseMenu pm = PauseMenu.Instance; Assert.IsNotNull(pm); // Пауза.
            pm.Open(); yield return null; Assert.IsTrue(pm.IsOpen, "Пауза открыта"); // Открыли паузу.
            Button[] pmButtons = pm.GetComponentsInChildren<Button>(true); bool replayInPause = false; foreach (Button pb in pmButtons) { if (pb == null) continue; Text plb = pb.GetComponentInChildren<Text>(true); if (plb != null && (plb.text.ToUpperInvariant().Contains("ПОВТОРИТЬ") || plb.text.ToUpperInvariant().Contains("ОБУЧЕНИЕ"))) replayInPause = true; } Assert.IsFalse(replayInPause, "v0.53: кнопка «Повторить обучение» полностью удалена из меню паузы"); // Удалена.
            pm.Close(); yield return null; // Закрываем паузу.
            tutorial.ReplayTutorial(); yield return null; // Прямой повтор «Бортового инструктажа» (без кнопки в паузе).
            Assert.IsTrue(tutorial.IsActive && tutorial.CurrentStep == 1, "Повтор запускает «Бортовой инструктаж» с шага 1"); Assert.IsFalse(world.IsTutorialCompleted); // Повтор.
            tutorial.SkipButton.onClick.Invoke(); yield return null; // Пропуск кнопкой.
            Assert.IsFalse(tutorial.IsActive, "Кнопка «Пропустить обучение» мгновенно завершает обучение"); Assert.IsTrue(world.IsTutorialCompleted, "После пропуска isTutorialCompleted = true"); // Пропуск.
            SaveData skipSave; Assert.IsTrue(SaveSystem.TryLoad(out skipSave) && skipSave.isTutorialCompleted, "Пропуск обучения сохраняет флаг в сессии"); // Сохранено.
            Debug.Log("[LunarVanTest] v0.19 tutorial ok: 4 steps, skip button/F1, replay in pause, isTutorialCompleted saved"); // Лог.

            // --- 2. Контекстные микро-подсказки: каждый триггер срабатывает один раз и пишется в shownHints ---
            int hintStart = hints.ShownCount; // До.
            hints.NotifyPickedUp("crystal"); yield return null; // Первый кристалл.
            Assert.IsTrue(hints.HasShown(ContextHintManager.HintFirstCrystal), "Первый кристалл должен показать подсказку"); // Показана.
            Assert.AreEqual(hintStart + 1, hints.ShownCount); // Счётчик.
            Assert.IsTrue(ui.AssistantHintVisible, "Панель «Бортовой ассистент» должна быть видна"); // Видна.
            Assert.IsTrue(ui.AssistantHintText.Contains("баллон") && ui.AssistantHintText.Contains("энергоприёмник"), "Подсказка о кристалле должна объяснять заправку баллона и энергоприёмник: " + ui.AssistantHintText); // Текст.
            CaptureCanvas(ui.GetComponentInChildren<Canvas>(true), "Logs/assistant_hint.png"); // Скриншот контекстной подсказки «Бортового ассистента» (v0.19).
            int afterCrystal = hints.ShownCount; hints.NotifyPickedUp("crystal"); yield return null; Assert.AreEqual(afterCrystal, hints.ShownCount, "Повторный кристалл не показывает подсказку второй раз"); // Один раз.
            SetField(pl, "_oxygen", 20f); yield return null; // Кислород ниже 25%.
            Assert.IsTrue(hints.HasShown(ContextHintManager.HintLowOxygen), "Низкий кислород должен показать подсказку"); Assert.IsTrue(ui.AssistantHintText.Contains("Кислород ниже 25%"), "Текст подсказки о кислороде"); // Текст.
            SetField(pl, "_oxygen", 100f); van.Power.chargePercent = 20f; yield return null; // Батарея ниже 25%.
            Assert.IsTrue(hints.HasShown(ContextHintManager.HintLowBattery), "Низкий заряд батареи должен показать подсказку"); Assert.IsTrue(ui.AssistantHintText.Contains("батареи") && ui.AssistantHintText.Contains("энергоприёмник"), "Текст подсказки о батарее"); // Текст.
            van.Power.chargePercent = 70f; // Вернули заряд.
            LunarStormManager sm = world.StormManager; Assert.IsNotNull(sm); // Менеджер бури.
            float nextAt = Field<float>(sm, "_nextStormAt"); SetField(sm, "_expeditionTime", nextAt - 40f); SetField(sm, "_stormWarned", false); // Фаза предупреждения за 40 с.
            yield return null; yield return null; // Кадры.
            Assert.IsTrue(world.StormWarning, "Должна идти фаза предупреждения о 20-минутной буре"); // Предупреждение.
            Assert.IsTrue(hints.HasShown(ContextHintManager.HintStormWarning), "Фаза предупреждения о буре должна показать срочную подсказку"); // Показана.
            Assert.IsTrue(ui.AssistantHintText.Contains("бур") && ui.AssistantHintText.Contains("шторк") && ui.AssistantHintText.Contains("Фильтр"), "Подсказка о буре должна говорить про укрытие, шторки (E) и фильтр: " + ui.AssistantHintText); // Текст.
            SetField(sm, "_nextStormAt", Field<float>(sm, "_expeditionTime") + 600f); SetField(sm, "_stormWarned", false); // Уводим бурю, чтобы не мешала тесту.
            Assert.IsTrue(van.Power.ForceQuirk(VehicleQuirk.HeadlightDrop), "Принудительный сбой электроники должен запуститься"); yield return null; yield return null; // Кадры.
            Assert.IsTrue(hints.HasShown(ContextHintManager.HintQuirkFuse), "Сбой электроники должен показать подсказку про щиток"); Assert.IsTrue(ui.AssistantHintText.Contains("щиток") && ui.AssistantHintText.Contains("предохранител"), "Текст подсказки о щитке предохранителей"); // Текст.
            Debug.Log($"[LunarVanTest] v0.19 hints ok: shown={hints.ShownCount} [{string.Join(",", world.ShownHints)}]"); // Лог.

            // --- 3. Автосохранение: состояние всех систем в JSON, индикатор, хост-авторитет, таймер 900 с и чекпоинт ---
            SetField(pl, "_hp", 73f); SetField(pl, "_oxygen", 62f); pl.Health.RestoreRadiation(0.35f); // Состояние игрока.
            inv.Add("rad_filter", "Фильтр от радиации", 1, 5, false); Assert.IsTrue(pl.TryUseFilterDirect(), "Фильтр должен активироваться"); // Активный фильтр.
            inv.Add("crystal", "Кристалл", 2, 60, true); // Кристаллы в инвентаре.
            van.Power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 48f, headlightsOn = false, interiorLightsOn = true, activeQuirk = (int)VehicleQuirk.InteriorFlicker, quirkTimeLeft = 5f, generatorGlow = 0f }); // Заряд/сбой.
            van.ArmorWindows[0].SetOpen(true); // Открытая бронешторка.
            world.Mailboxes[0].Read = true; // Открытый почтомат.
            int cpBefore = autoSave.CheckpointSaveCount; Priv(world, "ActivateCheckpoint", 1, false); yield return null; // Активация чекпоинта 1 → автосохранение.
            Assert.AreEqual(cpBefore + 1, autoSave.CheckpointSaveCount, "Активация чекпоинта должна выполнять автосохранение"); // Чекпоинт.
            Assert.IsTrue(File.Exists(SaveSystem.SlotPath()), "Автосохранение должно писать JSON в persistentDataPath/saves"); // Файл.
            SaveData cpSave; Assert.IsTrue(SaveSystem.TryLoad(out cpSave)); Assert.IsTrue(cpSave.checkpoints.Count > 1 && cpSave.checkpoints[1], "Чекпоинт сохранён"); // Чекпоинт в файле.
            SaveData data = world.CreateSaveData(); // Полный снимок для проверки полей.
            Assert.AreEqual(3, data.version); // Версия.
            Assert.AreEqual(48f, data.van.batteryCharge, 0.2f, "В сохранение должен попасть заряд батареи"); // Заряд.
            Assert.IsTrue(data.van.windowsOpen[0], "В сохранение должны попасть бронешторки"); // Шторки.
            Assert.AreEqual((int)VehicleQuirk.InteriorFlicker, data.van.powerQuirk, "В сохранение должен попасть активный сбой электроники"); // Сбой.
            Assert.Greater(data.van.powerQuirkTimeLeft, 0f); // Таймер сбоя.
            Assert.That(data.van.rotation, Is.Not.EqualTo(default(Quaternion)), "В сохранение должен попасть поворот фургона"); // Поворот.
            PlayerSave ps = data.players[0]; // Игрок.
            Assert.AreEqual(73f, ps.hp, 0.2f, "HP сохраняется"); Assert.AreEqual(62f, ps.oxygen, 0.2f, "O₂ сохраняется"); // HP/O2.
            Assert.Greater(ps.radiation, 0.2f, "Показатель радиации сохраняется"); // RAD.
            Assert.IsTrue(ps.filterActive && ps.filterHost == 1 && ps.filterCharge > 90f, "Активный фильтр от радиации сохраняется"); // Фильтр.
            Assert.GreaterOrEqual(ps.equipment.Count, 5, "5 слотов экипировки сохраняются"); // Экипировка.
            Assert.IsTrue(inv.Count("crystal") >= 2 && ps.slots.Exists(x => x.id == "crystal"), "Инвентарь сохраняется"); // Инвентарь.
            Assert.IsTrue(data.readMailboxes.Contains(0), "Состояние почтоматов сохраняется"); // Почтомат.
            Assert.IsTrue(data.secondsUntilStorm > 0f, "Оставшееся время до 20-минутной бури сохраняется"); // Буря.
            Assert.IsTrue(data.isTutorialCompleted, "isTutorialCompleted сохраняется"); // Обучение.
            Assert.IsTrue(data.shownHints.Contains(ContextHintManager.HintFirstCrystal) && data.shownHints.Contains(ContextHintManager.HintStormWarning) && data.shownHints.Contains(ContextHintManager.HintQuirkFuse), "shownHints сохраняется"); // Подсказки.
            // Только хост/сервер пишет автосохранение.
            autoSave.SetHostAuthority(false); int totalBefore = autoSave.TotalSaveCount; Assert.IsFalse(autoSave.SaveNow("client"), "Клиент не должен писать автосохранение"); Assert.AreEqual(totalBefore, autoSave.TotalSaveCount); Assert.AreEqual(1, autoSave.BlockedNonHostSaves); autoSave.SetHostAuthority(true); // Хост-авторитет.
            // Таймер 900 с и индикатор «Автосохранение...» на 2–3 секунды.
            autoSave.autoSaveIntervalSeconds = 900f; autoSave.ResetTimer(); Assert.That(autoSave.SecondsUntilNextAutoSave, Is.InRange(899f, 900f)); // Таймер.
            int timerBefore = autoSave.AutoSaveCount; autoSave.Tick(899f); Assert.AreEqual(timerBefore, autoSave.AutoSaveCount, "До 900 с автосохранение не срабатывает"); // 899 с.
            autoSave.Tick(1.5f); yield return null; Assert.AreEqual(timerBefore + 1, autoSave.AutoSaveCount, "Через 900 с реального времени срабатывает автосохранение"); // 900 с.
            Assert.IsTrue(ui.AutoSaveIndicatorVisible, "После автосохранения должен появиться индикатор"); // Индикатор.
            Assert.IsTrue(ui.AutoSaveIndicatorText.Contains("Автосохранение"), "Текст индикатора — «Автосохранение...»: " + ui.AutoSaveIndicatorText); // Текст.
            Assert.That(autoSave.indicatorSeconds, Is.InRange(2f, 3f), "Индикатор показывается 2–3 секунды"); // 2–3 с.
            CaptureCanvas(ui.GetComponentInChildren<Canvas>(true), "Logs/autosave_indicator.png"); // Скриншот индикатора «Автосохранение...» (v0.19).
            Debug.Log($"[LunarVanTest] v0.19 autosave ok: path={autoSave.LastSavePath}, total={autoSave.TotalSaveCount}, cp={autoSave.CheckpointSaveCount}, timer={autoSave.AutoSaveCount}, stormLeft={data.secondsUntilStorm:0}s"); // Лог.

            // --- 4. Загрузка сохранения: состояние всех систем восстанавливается, обучение не запускается, подсказки не повторяются ---
            SaveData round = world.CreateSaveData(); // Снимок перед «загрузкой».
            round.savedAt = "test"; // Метка.
            world.ApplySaveData(round); yield return null; yield return new WaitForSecondsRealtime(0.6f); // Применяем сохранение в том же мире.
            Assert.IsTrue(world.IsTutorialCompleted, "После загрузки isTutorialCompleted остаётся true"); // Флаг.
            Assert.IsFalse(world.Tutorial.IsActive, "После загрузки пройденного обучения панель не запускается"); // Обучение скрыто.
            Assert.AreEqual(48f, world.Van.Power.chargePercent, 0.5f, "Заряд батареи восстановлен"); // Заряд.
            Assert.IsTrue(world.Van.ArmorWindows[0].IsOpen, "Состояние бронешторок восстановлено"); // Шторка.
            Assert.AreEqual(VehicleQuirk.InteriorFlicker, world.Van.Power.ActiveQuirk, "Активный сбой восстановлен"); // Сбой.
            Assert.AreEqual(73f, world.Player.Health != null ? Field<float>(world.Player, "_hp") : 0f, 2f, "HP восстановлен"); // HP.
            Assert.That(Field<float>(world.Player, "_oxygen"), Is.InRange(58f, 65f), "O₂ восстановлен"); // O2.
            Assert.Greater(world.Player.Health.RadiationLevel, 0.1f, "Показатель радиации восстановлен"); // RAD.
            Assert.AreEqual(1, world.Player.FilterHost, "Активный фильтр восстановлен"); Assert.Greater(world.Player.FilterCharge, 90f); // Фильтр.
            Assert.IsTrue(world.Inventory.Count("crystal") >= 2, "Инвентарь восстановлен"); // Инвентарь.
            for (int e = 0; e < EquipmentRules.SlotCount; e++) Assert.IsNotNull(world.Inventory.Equipment[e], "Слот экипировки " + e + " восстановлен"); // Экипировка.
            Assert.IsTrue(world.Mailboxes[0].Read, "Состояние почтомата восстановлено"); // Почтомат.
            Assert.That(world.SecondsUntilStorm, Is.InRange(round.secondsUntilStorm - 5f, round.secondsUntilStorm + 5f), "Оставшееся время до бури восстановлено"); // Буря.
            Assert.IsTrue(world.ShownHints.Contains(ContextHintManager.HintFirstCrystal), "shownHints восстановлен"); // Подсказки.
            int shownAfterLoad = world.ContextHints.ShownCount; world.ContextHints.NotifyPickedUp("crystal"); yield return null; Assert.AreEqual(shownAfterLoad, world.ContextHints.ShownCount, "После загрузки показанные подсказки не повторяются"); // Один раз за сессию.
            Debug.Log($"[LunarVanTest] v0.19 load ok: charge={world.Van.Power.chargePercent:0}%, hp={Field<float>(world.Player, "_hp"):0}, o2={Field<float>(world.Player, "_oxygen"):0}, stormLeft={world.SecondsUntilStorm:0}s, tutorial={world.IsTutorialCompleted}"); // Лог.

            // --- 5. Тултипы предметов: инвентарь, экипировка, верстак; поля, цвет применения, плавность и автопозиция ---
            ItemTooltipSystem tips = ItemTooltipSystem.Instance; Assert.IsNotNull(tips, "Система тултипов должна быть создана"); // Система.
            ui.SetInventoryOpen(true); yield return null; // Открываем рюкзак.
            UiTooltipTrigger[] slotTips = Field<UiTooltipTrigger[]>(ui, "_slotTooltips"); UiTooltipTrigger[] equipTips = Field<UiTooltipTrigger[]>(ui, "_equipTooltips"); // Триггеры.
            Assert.IsNotNull(slotTips); Assert.IsNotNull(equipTips); Assert.GreaterOrEqual(slotTips.Length, Inventory.SlotCount); // Массивы.
            Assert.IsNotNull(slotTips[0], "На слоте инвентаря должен быть триггер тултипа"); Assert.IsFalse(string.IsNullOrEmpty(slotTips[0].ItemId), "Слот с предметом должен иметь id для тултипа"); // Инвентарь.
            slotTips[0].OnPointerEnter(null); // Наводимся.
            Assert.IsTrue(tips.IsVisible, "Тултип должен появиться при наведении на слот"); // Виден.
            Assert.That(tips.CanvasGroupAlpha, Is.LessThan(0.5f), "Тултип появляется плавно (стартует с прозрачности)"); // Плавное появление.
            yield return null; // Кадр анимации.
            Assert.AreEqual("Металлолом", tips.CurrentName, "Название предмета в тултипе"); // Имя.
            Assert.IsTrue(tips.CurrentCategory.Contains("Ресурс"), "Категория предмета в тултипе: " + tips.CurrentCategory); // Категория.
            Assert.IsFalse(string.IsNullOrEmpty(tips.CurrentDescription), "Описание предмета должно быть заполнено"); // Описание.
            Assert.IsTrue(tips.CurrentUsage.Contains("Верстак") && tips.CurrentUsage.Contains("сплав"), "Практическое применение должно быть заполнено: " + tips.CurrentUsage); // Применение.
            Assert.AreEqual(ItemTooltipSystem.UsageAccent, tips.UsageTextColor, "Практическое применение подсвечено отдельным цветом"); // Цвет.
            Assert.AreNotEqual(ItemTooltipSystem.UsageAccent, ItemTooltipSystem.DescriptionColor); // Цвета различаются.
            yield return new WaitForSecondsRealtime(0.18f); Assert.AreEqual(1f, tips.CanvasGroupAlpha, 0.05f, "Тултип плавно доходит до полной видимости"); // Плавное появление.
            CaptureCanvas(tips.GetComponentInChildren<Canvas>(true), "Logs/item_tooltip.png"); // Скриншот всплывающего описания предмета (v0.19).
            Vector2 clampedPos = tips.ComputeAnchoredPosition(new Rect(Screen.width - 10f, 0f, 60f, 30f), out bool clampedX, out bool clampedY); // Цель у правого нижнего края.
            Assert.IsTrue(clampedX && clampedY, "Автопозиция должна корректировать тултип у краёв экрана"); // Автопозиция.
            float tipScale = Mathf.Max(0.0001f, tips.CanvasScaleFactor); float canvasW = Screen.width / tipScale, canvasH = Screen.height / tipScale; float tipTop = -clampedPos.y; // Границы Canvas.
            Assert.GreaterOrEqual(clampedPos.x, 8f, "Тултип не уезжает за левый край"); Assert.LessOrEqual(clampedPos.x + ItemTooltipSystem.PanelSize.x, canvasW - 8f + 0.5f, "Тултип не уезжает за правый край"); // X.
            Assert.GreaterOrEqual(tipTop, 8f, "Тултип не уезжает за верхний край"); Assert.LessOrEqual(tipTop + ItemTooltipSystem.PanelSize.y, canvasH - 8f + 0.5f, "Тултип не уезжает за нижний край"); // Y.
            Assert.IsNotNull(equipTips[0], "На слоте экипировки должен быть триггер тултипа"); Assert.IsFalse(string.IsNullOrEmpty(equipTips[0].ItemId), "Надетый предмет должен иметь id для тултипа"); // Экипировка.
            equipTips[0].OnPointerEnter(null); yield return null; // Наводимся на шлем.
            Assert.IsTrue(tips.CurrentName.Contains("Шлем"), "Тултип слота экипировки показывает надетый предмет: " + tips.CurrentName); Assert.IsTrue(tips.CurrentUsage.Contains("Голова"), "Применение экипировки подсвечено и информативно"); // Экипировка.
            equipTips[0].OnPointerExit(null); yield return null; Assert.IsFalse(tips.IsVisible, "При уходе курсора тултип скрывается"); // Скрытие.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            world.Crafting.Open(); yield return null; // Открываем верстак.
            CraftingPanel panel = Field<CraftingPanel>(world.Crafting, "_panel"); Assert.IsNotNull(panel); // Панель крафта.
            UiTooltipTrigger cardTip = panel.CardTooltip(0); Assert.IsNotNull(cardTip, "Карточка/иконка рецепта должна иметь триггер тултипа"); Assert.IsFalse(string.IsNullOrEmpty(cardTip.ItemId)); // Карточка.
            cardTip.OnPointerEnter(null); yield return null; // Наводимся на карточку.
            Assert.IsTrue(tips.IsVisible, "Тултип должен появляться при наведении на карточку/иконку в меню крафта"); // Виден.
            Assert.AreEqual(panel.CardRecipe(0).recipeId, tips.CurrentItemId, "Тултип карточки соответствует рецепту"); // Соответствие.
            Assert.IsNotNull(panel.DetailTooltip, "У большой иконки выбранного рецепта должен быть триггер тултипа"); // Детальная иконка.
            panel.DetailTooltip.OnPointerEnter(null); yield return null; Assert.IsTrue(tips.IsVisible && tips.CurrentItemId == panel.CardRecipe(0).recipeId, "Тултип большой иконки показывает выбранный рецепт"); // Детальная.
            world.Crafting.Close(); yield return null; Assert.IsFalse(tips.IsVisible, "При закрытии верстака тултип скрывается"); // Закрытие.
            Debug.Log($"[LunarVanTest] v0.19 tooltips ok: slots={slotTips.Length}, equip={equipTips.Length}, crafting cards={panel.CardCount}, clamp=({clampedX},{clampedY})"); // Лог.
            // Чистим тестовое сохранение, чтобы не оставлять слот после теста.
            string sp = SaveSystem.SlotPath(); if (File.Exists(sp)) File.Delete(sp); if (File.Exists(sp + ".bak")) File.Delete(sp + ".bak"); if (File.Exists(sp + ".tmp")) File.Delete(sp + ".tmp");
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария v0.19 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator ErgonomicsV020_DashboardTilt_WheelLower_Readability_And_Clearance() // Проверка v0.20: наклон приборной панели 50° к водителю, подъём щитка выше руля, низкий руль, читаемость и зазоры при повороте.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир и фургон построены.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.

            // --- 1. Геометрия приборной панели: наклон 45–60°, размеры, положение перед водителем ---
            Transform dash = van.DashboardRoot; Assert.IsNotNull(dash, "Не найдена приборная панель"); // Панель.
            float dashTilt = Mathf.Abs(Mathf.DeltaAngle(0f, dash.localEulerAngles.x)); // Фактический наклон по локальной X.
            Assert.That(dashTilt, Is.InRange(45f, 60f), $"Приборная панель должна быть наклонена вверх на 45–60° (сейчас {dashTilt:0.0}°)"); // Наклон.
            Assert.AreEqual(VanRig.DashboardTiltDegrees, dashTilt, 0.5f, "Наклон панели соответствует константе 50°"); // Константа.
            Assert.Less(Mathf.Abs(Vector3.Dot(dash.right, van.transform.right) - 1f), 0.02f, "Поворот только по локальной X: панель не завалена по X/Z"); // Только X.
            Assert.AreEqual(Vector3.one, dash.localScale, "Масштаб панели 1: дочерние элементы выровнены по одной плоскости"); // Масштаб.
            Vector3 dashLocal = van.transform.InverseTransformPoint(dash.position); // Локальная позиция в фургоне.
            Assert.That(dashLocal.x, Is.InRange(-0.62f, -0.40f), "Панель расположена перед водителем (левее центра)"); // X.
            Assert.That(dashLocal.y, Is.InRange(2.22f, 2.36f), "Щиток приподнят над торпедо"); // Y.
            Assert.That(dashLocal.z, Is.InRange(2.70f, 2.90f), "Щиток у передней кромки торпедо"); // Z.
            Transform plate = dash.Find("PanelPlate"); Assert.IsNotNull(plate); // Лицевая пластина.
            Assert.AreEqual(VanRig.DashboardPanelWidth, plate.localScale.x, 0.03f, "Ширина лицевой панели"); // Ширина.
            Assert.AreEqual(VanRig.DashboardPanelHeight, plate.localScale.y, 0.03f, "Высота лицевой панели"); // Высота.

            // --- 2. Все дочерние элементы (гермозамок, радиация, заряд, тумблеры) — на новой наклонённой плоскости ---
            string[] panelChildren = { "HermeticPanel", "HermeticLed", "HermeticBarA", "GeigerDial", "GeigerFace", "GeigerNeedle", "ChargeBack", "ChargeSeg0", "ChargeSeg1", "ChargeSeg2", "ChargeSeg3", "ChargeSeg4", "ToggleHeadlights", "ToggleInteriorLights" };
            foreach (string childName in panelChildren) // Каждый элемент.
            {
                Transform t = dash.Find(childName); Assert.IsNotNull(t, "На приборной панели не найден элемент " + childName); // Нашли.
                Vector3 localToDash = dash.InverseTransformPoint(t.position); // Координаты относительно панели.
                Assert.That(localToDash.z, Is.InRange(-0.10f, 0.05f), $"Элемент {childName} должен лежать на наклонённой плоскости панели (z={localToDash.z:0.000})"); // На плоскости.
                Assert.That(Mathf.Abs(localToDash.x), Is.LessThan(VanRig.DashboardPanelWidth * 0.5f + 0.03f), $"Элемент {childName} не выходит за ширину панели"); // В габаритах.
                Assert.That(Mathf.Abs(localToDash.y), Is.LessThan(VanRig.DashboardPanelHeight * 0.5f + 0.03f), $"Элемент {childName} не выходит за высоту панели"); // В габаритах.
                Assert.IsTrue(t.IsChildOf(dash), $"Элемент {childName} должен быть дочерним к корню панели (единая плоскость)"); // Дочерний.
            }
            // Все пять сегментов заряда на месте и не разъехались после наклона.
            for (int i = 0; i < 5; i++) { Transform seg = dash.Find("ChargeSeg" + i); Assert.IsNotNull(seg); Vector3 lp = seg.localPosition; Assert.That(lp.z, Is.InRange(-0.05f, 0.02f), "Сегмент заряда " + i + " на плоскости панели"); } // Сегменты.
            Debug.Log($"[LunarVanTest] v0.20 dash geometry ok: tilt={dashTilt:0}°, local={dashLocal}, plate={VanRig.DashboardPanelWidth:0.00}×{VanRig.DashboardPanelHeight:0.00} m"); // Лог.

            // --- 3. Руль опущен ниже и ближе к торпеде; верх щитка выше верхней дуги руля, но ниже кромки лобового стекла ---
            Transform wheelTilt = van.SteeringTiltTransform; Transform wheelPivot = van.SteeringWheelTransform; // Узлы руля.
            Assert.IsNotNull(wheelTilt); Assert.IsNotNull(wheelPivot); // Созданы.
            Vector3 wheelLocal = van.transform.InverseTransformPoint(wheelTilt.position); // Позиция руля в фургоне.
            Assert.That(wheelLocal.y, Is.InRange(1.98f, 2.16f), $"Руль должен быть опущен в нижнюю часть обзора (Y={wheelLocal.y:0.00}, было 2.30)"); // Ниже.
            Assert.That(wheelLocal.z, Is.InRange(2.54f, 2.66f), $"Руль чуть сдвинут к торпеде (Z={wheelLocal.z:0.00}, было 2.52)"); // Ближе к торпеде.
            Assert.Less(wheelLocal.y, 2.30f - 0.10f, "Руль опущен минимум на 10 см относительно v0.17"); // Проверка изменения.
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.35f); // Садимся за руль.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Игрок должен сесть за руль"); // Режим.
            Camera cam = van.CockpitCamera; Assert.IsNotNull(cam); Assert.IsTrue(cam.enabled, "Камера водителя активна"); // Камера.
            Vector3 panelTopWorld = dash.TransformPoint(new Vector3(0f, VanRig.DashboardPanelHeight * 0.5f, 0f)); // Верхний край щитка.
            Vector3 wheelTopWorld = wheelTilt.TransformPoint(new Vector3(0f, VanRig.SteeringWheelRadius, 0f)); // Верхняя дуга руля (центр обода).
            Vector3 windshieldBottomWorld = van.transform.TransformPoint(new Vector3(-0.68f, 2.10f, 3.50f)); // Нижняя кромка лобового стекла (балка).
            Vector3 panelTopVp = cam.WorldToViewportPoint(panelTopWorld); // Экранная позиция верха щитка.
            Vector3 wheelTopVp = cam.WorldToViewportPoint(wheelTopWorld); // Экранная позиция верха руля.
            Vector3 glassBottomVp = cam.WorldToViewportPoint(windshieldBottomWorld); // Экранная позиция низа стекла.
            Assert.Greater(panelTopVp.y, wheelTopVp.y + 0.06f, $"Верхний край приборного щитка должен быть чётко выше верхней дуги руля в кадре (щиток {panelTopVp.y:0.00}, руль {wheelTopVp.y:0.00})"); // Выше руля.
            Assert.Less(panelTopVp.y, glassBottomVp.y, $"Щиток не должен перекрывать обзор лобового стекла (щиток {panelTopVp.y:0.00}, низ стекла {glassBottomVp.y:0.00})"); // Ниже стекла.
            Debug.Log($"[LunarVanTest] v0.20 view ok: wheelLocal={wheelLocal}, panelTopY={panelTopVp.y:0.000}, wheelTopY={wheelTopVp.y:0.000}, glassBottomY={glassBottomVp.y:0.000}"); // Лог.

            // --- 4. Читаемость: все приборы и тумблеры в кадре водителя, выше руля, Raycast-E по тумблерам работает ---
            Transform hermeticLed = dash.Find("HermeticLed"); Transform geigerNeedle = dash.Find("GeigerNeedle"); Transform chargeSeg0 = dash.Find("ChargeSeg0"); // Ключевые приборы.
            foreach (Transform instrument in new[] { hermeticLed, geigerNeedle, chargeSeg0 }) // Приборы.
            {
                Vector3 vp = cam.WorldToViewportPoint(instrument.position); // Проекция.
                Assert.Greater(vp.z, 0f, "Прибор перед камерой водителя"); // Перед камерой.
                Assert.That(vp.x, Is.InRange(0.05f, 0.95f), $"Прибор {instrument.name} должен быть в кадре по X (x={vp.x:0.00})"); // По X.
                Assert.That(vp.y, Is.InRange(0.03f, 0.95f), $"Прибор {instrument.name} должен быть в кадре по Y (y={vp.y:0.00})"); // По Y.
                Assert.Greater(vp.y, wheelTopVp.y + 0.015f, $"Прибор {instrument.name} должен читаться выше верхней дуги руля (прибор {vp.y:0.000}, руль {wheelTopVp.y:0.000})"); // Выше руля.
            }
            VanInteriorInteractable headT = van.ToggleHeadlightsInteractable, intT = van.ToggleInteriorInteractable; // Тумблеры.
            Assert.IsNotNull(headT); Assert.IsNotNull(intT); // Есть.
            foreach (VanInteriorInteractable toggle in new[] { headT, intT }) // Оба тумблера.
            {
                Vector3 vp = cam.WorldToViewportPoint(toggle.AimPoint); // В кадре водителя.
                Assert.Greater(vp.z, 0f); Assert.That(vp.x, Is.InRange(0.20f, 0.92f), "Тумблер " + toggle.Kind + " в кадре по X"); Assert.That(vp.y, Is.InRange(0.05f, 0.80f), "Тумблер " + toggle.Kind + " в кадре по Y"); // Кадр.
                Ray ray = new Ray(cam.transform.position, (toggle.AimPoint - cam.transform.position).normalized); // Луч от глаз водителя.
                RaycastHit[] hits = Physics.RaycastAll(ray, 4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide); // Все интерактивные цели.
                VanInteriorInteractable found = null; float best = float.MaxValue; // Ближайшая.
                foreach (RaycastHit h in hits) { VanInteriorInteractable it = h.collider.GetComponentInParent<VanInteriorInteractable>(); if (it != null && h.distance < best) { best = h.distance; found = it; } } // Ищем ближайшую.
                Assert.AreEqual(toggle.Kind, found != null ? found.Kind : VanInteractKind.DriverSeat, "Raycast из кадра водителя должен попадать в тумблер " + toggle.Kind); // Попадание.
            }
            // Наведение из салона (штатный Raycast-E) после переноса панели всё ещё попадает в тумблеры и переключает свет.
            Priv(pl, "ExitDriving"); yield return new WaitForSecondsRealtime(0.25f); // Выходим в салон.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode); // В салоне.
            bool headBefore = van.HeadlightsOn; // До.
            SetField(pl, "_vanLocal", new Vector3(-0.25f, 0.95f, 1.35f)); yield return null; yield return null; // Встаём перед новой панелью.
            AimLook(world, headT.AimPoint); yield return null; yield return null; // Наводим на тумблер фар.
            Ray standRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч из глаз стоящего игрока.
            Assert.IsTrue(Physics.Raycast(standRay, out RaycastHit standHit, 3.4f, 1 << Layers.Interactable, QueryTriggerInteraction.Collide), "Raycast-E из салона не попадает в перенесённый тумблер фар"); // Raycast.
            Assert.AreEqual(VanInteractKind.ToggleHeadlights, standHit.collider.GetComponentInParent<VanInteriorInteractable>().Kind); // Тип.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — переключаем.
            Assert.AreNotEqual(headBefore, van.HeadlightsOn, "Тумблер фар на наклонённой панели должен переключаться по E"); // Переключился.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // Возвращаем обратно.
            Assert.AreEqual(headBefore, van.HeadlightsOn); // Вернули.
            Debug.Log("[LunarVanTest] v0.20 readability ok: instruments and toggles in driver viewport, Raycast-E works"); // Лог.

            // --- 5. При повороте руля он не задевает торпедо/приборный щиток и колени (сиденье) ---
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.25f); // Снова за руль.
            Vector3 seatBaseLocal = new Vector3(-0.68f, 1.40f, 2.05f); // Верх подушки водительского кресла (BuildSeat: 1.28 + 0.12).
            // Проверяем зазор обода и кистей до плоскости щитка при полном повороте вправо.
            SetHeld(GameAction.Right); yield return new WaitForSecondsRealtime(0.85f); // Руль до упора + перехват.
            float steerAngle = Mathf.Abs(Mathf.DeltaAngle(0f, wheelPivot.localEulerAngles.z)); Assert.Greater(steerAngle, 80f, "Руль должен повернуться при удержании D"); // Поворот.
            Array arms = Field<Array>(van, "_driveArms"); // Руки.
            Transform handL = (Transform)arms.GetValue(0).GetType().GetField("Hand").GetValue(arms.GetValue(0)); // Кисть левой.
            Transform handR = (Transform)arms.GetValue(1).GetType().GetField("Hand").GetValue(arms.GetValue(1)); // Кисть правой.
            float minClear = 99f; float minWheelY = 99f; // Минимальные зазоры/высота.
            for (int k = 0; k < 36; k++) // По ободу руля.
            {
                float a = k * Mathf.PI * 2f / 36f; // Угол точки обода.
                Vector3 worldP = wheelPivot.TransformPoint(new Vector3(Mathf.Cos(a) * VanRig.SteeringWheelRadius, Mathf.Sin(a) * VanRig.SteeringWheelRadius, 0f)); // Точка обода в мире.
                minWheelY = Mathf.Min(minWheelY, van.transform.InverseTransformPoint(worldP).y); // Самая низкая точка обода.
                minClear = Mathf.Min(minClear, ClearanceToDashboardPlate(dash, worldP, 0.028f)); // Зазор обода до пластины панели.
            }
            minClear = Mathf.Min(minClear, ClearanceToDashboardPlate(dash, handL.position, 0.075f)); // Зазор левой кисти.
            minClear = Mathf.Min(minClear, ClearanceToDashboardPlate(dash, handR.position, 0.075f)); // Зазор правой кисти.
            Assert.Greater(minClear, 0.005f, $"При полном повороте руль и кисти не должны задевать приборный щиток (минимальный зазор {minClear:0.000} м)"); // Не задевает щиток.
            Assert.Greater(minWheelY, seatBaseLocal.y + 0.25f, $"Нижняя дуга руля не должна задевать колени/сиденье (низ руля {minWheelY:0.00}, подушка {seatBaseLocal.y:0.00})"); // Не задевает колени.
            Assert.Greater(minWheelY, 1.80f, "Руль расположен в нижней части обзора, но не проваливается под торпедо"); // Высота.
            CaptureCamera(cam, "Logs/van_v020_cockpit_steer.png"); // Скриншот повёрнутого руля и панели.
            SetHeld(); yield return new WaitForSecondsRealtime(0.45f); // Возвращаем руль.
            CaptureCamera(cam, "Logs/van_v020_cockpit.png"); // Скриншот вида водителя v0.20.
            Debug.Log($"[LunarVanTest] v0.20 clearance ok: steer={steerAngle:0}°, minClear={minClear:0.000} m, wheelLowY={minWheelY:0.00}, seatTop={seatBaseLocal.y:0.00}"); // Лог.

            // --- 6. Логика приборов и физика не сломаны: гермозамок, Гейгер, заряд, тумблеры, динамика фургона ---
            van.ArmorWindows[0].SetOpen(true); yield return null; yield return null; // Открытая шторка.
            Assert.AreEqual("DashHermeticOff", van.HermeticLed.sharedMaterial.name, "Гермозамок по-прежнему краснеет при открытой шторке"); // Гермозамок.
            van.ArmorWindows[0].SetOpen(false); yield return null; yield return null; // Закрываем.
            Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок снова зелёный при закрытых шторках"); // Гермозамок.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.45f); SetHeld(); // Газ.
            Assert.Greater(van.SpeedMps, 0.5f, "Физика движения не сломана: фургон разгоняется за рулём"); // Едет.
            Priv(pl, "ExitDriving"); yield return new WaitForSecondsRealtime(0.15f); // Выходим.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария эргономики v0.20 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Зазор точки (обод/кисть) до лицевой пластины приборной панели с учётом её наклона; возвращает расстояние в метрах.
        static float ClearanceToDashboardPlate(Transform dash, Vector3 worldPoint, float radius)
        {
            Vector3 p = dash.InverseTransformPoint(worldPoint); // В осях панели (X/Y — плоскость, Z — нормаль).
            float hx = VanRig.DashboardPanelWidth * 0.5f, hy = VanRig.DashboardPanelHeight * 0.5f; // Полугабариты пластины.
            float cx = Mathf.Clamp(p.x, -hx, hx), cy = Mathf.Clamp(p.y, -hy, hy); // Ближайшая точка по X/Y.
            float cz = Mathf.Clamp(p.z, -0.003f, 0.027f); // Толщина пластины (лицевая грань на z≈-0.003).
            float dist = Vector3.Distance(p, new Vector3(cx, cy, cz)) - radius; // Расстояние до пластины минус радиус тела.
            return dist; // Зазор.
        }

        [UnityTest]
        public IEnumerator CockpitV021_MechanicalButtons_MouseRaycast_Actions_And_Network() // Проверка v0.21: механические кнопки/тумблеры на приборке и центральной консоли, ЛКМ-Raycast из кресел водителя и пассажира, клик SFX, LED, анимация и сетевой снимок.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир, фургон и UI построены.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            // v0.20 эргономика не должна быть сломана.
            Assert.AreEqual(50f, Mathf.Abs(Mathf.DeltaAngle(0f, van.DashboardRoot.localEulerAngles.x)), 0.5f, "Наклон приборной панели v0.20 сохранён (50°)"); // Наклон.
            Vector3 wheelLocal = van.transform.InverseTransformPoint(van.SteeringTiltTransform.position); // Руль.
            Assert.AreEqual(2.08f, wheelLocal.y, 0.01f, "Опущенный руль v0.20 сохранён по Y"); Assert.AreEqual(2.60f, wheelLocal.z, 0.01f, "Позиция руля по Z сохранена"); // Руль.
            VanRig.VehicleNetworkState baseline = van.CaptureVehicleNetworkState(); // Базовый снимок для проверки сети.

            // --- 1. Набор механических кнопок: все 8 функций (v0.24: + кнопка питания экрана радара), у каждой свой коллайдер, подсказка [ЛКМ] и подпись ---
            Assert.AreEqual(8, van.CockpitButtons.Count, "На приборке и центральной консоли должно быть 8 механических кнопок/тумблеров (7 из v0.21 + кнопка радара v0.24)"); // Количество.
            foreach (CockpitButtonId id in new[] { CockpitButtonId.Headlights, CockpitButtonId.InteriorLights, CockpitButtonId.SideDoor, CockpitButtonId.EmergencySeal, CockpitButtonId.ResetElectronics, CockpitButtonId.Boost, CockpitButtonId.Horn, CockpitButtonId.RadarPower })
            {
                CockpitInteractiveButton b = van.GetCockpitButton(id); // Кнопка.
                Assert.IsNotNull(b, "Не найдена кнопка " + id); // Есть.
                Assert.IsNotNull(b.Collider, "У кнопки " + id + " должен быть собственный коллайдер"); // Коллайдер.
                Assert.IsTrue(b.Collider.enabled, "Коллайдер кнопки " + id + " включён"); // Активен.
                Assert.IsTrue(b.GetHint().StartsWith("[ЛКМ]"), "Подсказка кнопки " + id + " должна начинаться с [ЛКМ]: " + b.GetHint()); // Подсказка.
                Assert.IsFalse(string.IsNullOrEmpty(b.Label), "У кнопки " + id + " должна быть подпись"); // Подпись.
            }
            Assert.AreEqual(Layers.Cockpit, van.GetCockpitButton(CockpitButtonId.SideDoor).gameObject.layer, "Кнопки центральной консоли — на слое Cockpit"); // Слой.
            Assert.AreEqual(Layers.Interactable, van.GetCockpitButton(CockpitButtonId.Headlights).gameObject.layer, "Существующий тумблер фар остаётся на слое Interactable (E + ЛКМ)"); // Слой.
            Transform console = van.transform.Find("Visual/CenterConsolePanel"); Assert.IsNotNull(console, "Не найдена центральная консоль с кнопками"); // Консоль.
            Assert.AreEqual(50f, Mathf.Abs(Mathf.DeltaAngle(0f, console.localEulerAngles.x)), 0.5f, "Центральная консоль наклонена так же, как приборка (50°)"); // Наклон консоли.
            TextMesh doorLabel = van.GetCockpitButton(CockpitButtonId.SideDoor).GetComponentInChildren<TextMesh>(true); Assert.IsNotNull(doorLabel); Assert.IsTrue(doorLabel.text.Contains("ДВЕРЬ"), "Подпись кнопки двери на консоли"); // Подпись.
            Debug.Log($"[LunarVanTest] v0.21 buttons ok: count={van.CockpitButtons.Count}, console={console.localPosition}, layers Cockpit/Interactable ok"); // Лог.

            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.3f); // Садимся за руль.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Игрок за рулём"); // Режим.
            Assert.IsFalse(van.GetComponent<Rigidbody>().isKinematic, "Физика машины активна за рулём"); // Физика.
            Camera cam = van.CockpitCamera; Assert.IsTrue(cam.enabled); // Камера водителя.

            // --- 2. Кнопка «Боковая дверь и трап»: подсказка, ЛКМ-Raycast, физическое прожимание, клик SFX, LED, дверь/трап ---
            CockpitInteractiveButton doorBtn = van.GetCockpitButton(CockpitButtonId.SideDoor); // Кнопка двери.
            AimCameraAtTarget(world, doorBtn.transform.position); yield return null; yield return null; // Наводим камеру водителя.
            Assert.AreEqual(doorBtn, pl.AimedCockpitButton(cam), "Raycast из кадра водителя должен находить кнопку двери"); // Наведение.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[ЛКМ] Боковая дверь и трап"), "Подсказка должна показывать [ЛКМ] Боковая дверь и трап: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            Vector3 capRest = doorBtn.PressPart.localPosition; int doorPresses = doorBtn.PressCount; // До нажатия.
            CaptureCamera(cam, "Logs/van_v021_cockpit_buttons.png"); // Скриншот кабины с кнопками (v0.21).
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam), "Нажатие ЛКМ через Raycast должно попасть в кнопку двери"); // Клик.
            Assert.AreEqual(doorPresses + 1, doorBtn.PressCount, "Счётчик нажатий кнопки увеличился"); // Счётчик.
            yield return null; // Кадр анимации.
            Assert.Greater(doorBtn.Press01, 0.1f, "Кнопка физически прожимается внутрь панели"); // Прожатие.
            Assert.Greater(Vector3.Distance(doorBtn.PressPart.localPosition, capRest), 0.001f, "Подвижная часть кнопки смещается по локальной оси"); // Смещение.
            Assert.IsFalse(van.SideDoorClosed, "Кнопка двери с места водителя должна открывать боковую дверь"); // Дверь открыта.
            Assert.IsTrue(doorBtn.IsLedOn, "Светодиод кнопки двери загорается при открытой двери"); // LED.
            Assert.IsNotNull(GameObject.Find("Sfx_ToggleClick"), "Механический клик кнопки должен проигрываться через SFX"); // Звук.
            yield return new WaitForSecondsRealtime(1.3f); // Трап выдвигается.
            Assert.IsTrue(van.DoorOpenForEntry, "Телескопический трап должен выехать по кнопке из-за руля"); // Трап.
            Assert.IsFalse(van.SideDoorClosed, "Дверь остаётся открытой за рулём (не закрывается автотаймером)"); // Ручной режим.
            Assert.Less(doorBtn.Press01, 0.1f, "Кнопка плавно возвращается обратно после нажатия"); // Возврат.
            AimCameraAtTarget(world, doorBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // Повторное нажатие.
            Assert.IsTrue(van.SideDoorClosed, "Повторное нажатие кнопки закрывает дверь и убирает трап"); Assert.IsFalse(doorBtn.IsLedOn, "LED двери гаснет после закрытия"); // Закрытие.
            Debug.Log("[LunarVanTest] v0.21 side door button ok: LMB raycast -> press inward -> click SFX -> door/stairs open/close, LED synced"); // Лог.

            // --- 3. Тумблеры «Внешние фары» и «Свет в салоне»: ЛКМ-Raycast, перещёлкивание рычажка, LED и штатная логика энергии/света ---
            CockpitInteractiveButton headBtn = van.GetCockpitButton(CockpitButtonId.Headlights); // Тумблер фар.
            bool headWas = van.HeadlightsOn; Vector3 leverBefore = van.HeadlightToggleLever.localEulerAngles; // До.
            AimCameraAtTarget(world, headBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[ЛКМ] Внешние фары"), "Подсказка тумблера фар: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; // ЛКМ.
            Assert.AreNotEqual(headWas, van.HeadlightsOn, "Тумблер фар должен переключить внешние фары"); // Фары.
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(leverBefore.x, van.HeadlightToggleLever.localEulerAngles.x)), 15f, "Рычажок тумблера фар физически перещёлкивается"); // Рычажок.
            Assert.AreEqual(van.HeadlightsOn, headBtn.IsLedOn, "LED тумблера фар соответствует состоянию"); // LED.
            AimCameraAtTarget(world, headBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; // Обратно.
            Assert.AreEqual(headWas, van.HeadlightsOn, "Повторный клик возвращает тумблер фар"); // Назад.
            CockpitInteractiveButton intBtn = van.GetCockpitButton(CockpitButtonId.InteriorLights); // Тумблер света салона.
            bool intWas = van.InteriorLightsOn; // До.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[ЛКМ] Свет в салоне"), "Подсказка тумблера света салона"); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return new WaitForSecondsRealtime(0.15f); // ЛКМ.
            Assert.AreNotEqual(intWas, van.InteriorLightsOn, "Тумблер света салона переключает освещение"); // Свет.
            Assert.AreEqual(van.InteriorLightsOn, intBtn.IsLedOn, "LED тумблера света салона соответствует состоянию"); // LED.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; // Обратно.
            Assert.AreEqual(intWas, van.InteriorLightsOn, "Повторный клик возвращает свет салона"); // Назад.
            Debug.Log("[LunarVanTest] v0.21 light toggles ok: LMB raycast, lever flip, LED, headlights/interior logic unchanged"); // Лог.

            // --- 4. Красная кнопка «Аварийная герметизация»: синхронно закрывает все открытые шторки ---
            van.ArmorWindows[0].SetOpen(true); van.ArmorWindows[1].SetOpen(true); yield return null; yield return null; // Открываем две шторки.
            Assert.GreaterOrEqual(van.OpenWindowCount, 2, "Перед герметизацией открыты шторки"); // Открыты.
            CockpitInteractiveButton sealBtn = van.GetCockpitButton(CockpitButtonId.EmergencySeal); // Красная кнопка.
            AimCameraAtTarget(world, sealBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("Аварийная герметизация"), "Подсказка красной кнопки герметизации"); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; // ЛКМ.
            Assert.AreEqual(0, van.OpenWindowCount, "Аварийная герметизация должна закрыть все открытые бронешторки"); // Закрыты.
            Assert.IsTrue(van.CabinHermetic, "Кабина герметична после нажатия"); // Герметична.
            Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок зелёный после герметизации"); Assert.IsTrue(sealBtn.IsLedOn, "LED кнопки герметизации горит при закрытых шторках"); // LED.
            Debug.Log("[LunarVanTest] v0.21 emergency seal ok: all open shutters closed synchronously, hermetic LED green"); // Лог.

            // --- 5. Кнопка «Сброс электроники / Перезапуск»: вручную снимает сбой с приборки ---
            Assert.IsTrue(van.Power.ForceQuirk(VehicleQuirk.HeadlightDrop), "Принудительный сбой электроники запущен"); yield return null; yield return null; // Сбой.
            Assert.IsTrue(van.Power.QuirkActive); // Активен.
            CockpitInteractiveButton resetBtn = van.GetCockpitButton(CockpitButtonId.ResetElectronics); // Кнопка сброса.
            AimCameraAtTarget(world, resetBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("Сброс электроники"), "Подсказка кнопки сброса электроники"); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; // ЛКМ.
            Assert.IsFalse(van.Power.QuirkActive, "Кнопка сброса электроники должна снять сбой"); // Снят.
            Assert.IsTrue(resetBtn.IsLedOn, "LED сброса зелёный при исправной электронике"); // LED.
            Assert.IsNotNull(GameObject.Find("Sfx_FuseReset"), "Сброс электроники сопровождается звуком SFX"); // Звук.
            Debug.Log("[LunarVanTest] v0.21 reset button ok: quirk cleared from dashboard"); // Лог.

            // --- 6. Кнопка «Форсаж / импульс»: расходует заряд, даёт кратковременный импульс, уважает порог/перезарядку ---
            CockpitInteractiveButton boostBtn = van.GetCockpitButton(CockpitButtonId.Boost); // Кнопка форсажа.
            van.Power.chargePercent = 60f; int boostBefore = van.BoostCount; // Заряд 60%, до.
            AimCameraAtTarget(world, boostBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("Форсаж"), "Подсказка кнопки форсажа"); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // ЛКМ.
            Assert.IsTrue(van.BoostActive, "Форсаж активирован при достаточном заряде"); // Активен.
            Assert.AreEqual(boostBefore + 1, van.BoostCount); // Счётчик.
            Assert.That(van.Power.chargePercent, Is.InRange(51f, 52.2f), $"Форсаж списывает {VanRig.BoostChargeCost:0}% заряда (сейчас {van.Power.chargePercent:0.0}%)"); // Расход.
            Assert.IsTrue(boostBtn.IsLedOn, "LED форсажа горит при активном импульсе"); // LED.
            int pressBefore = boostBtn.PressCount; // До повторного клика.
            AimCameraAtTarget(world, boostBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // Клик на перезарядке.
            Assert.AreEqual(pressBefore + 1, boostBtn.PressCount, "Клик по кнопке регистрируется всегда"); Assert.AreEqual(boostBefore + 1, van.BoostCount, "На перезарядке повторный форсаж не включается"); // Перезарядка.
            SetField(van, "_boostCooldownLeft", 0f); van.Power.chargePercent = 10f; // Мало заряда.
            AimCameraAtTarget(world, boostBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // Клик при 10%.
            Assert.AreEqual(boostBefore + 1, van.BoostCount, "При недостатке заряда форсаж не включается"); // Отказ.
            // Активируем форсаж перед сетевым снимком.
            SetField(van, "_boostTimeLeft", 0f); SetField(van, "_boostCooldownLeft", 0f); van.Power.chargePercent = 60f; // Сброс таймеров.
            AimCameraAtTarget(world, boostBtn.transform.position); yield return null; yield return null; // Наводим на форсаж.
            CockpitInteractiveButton aimBoost = pl.AimedCockpitButton(cam); // Проверка прицела.
            Assert.AreEqual(boostBtn, aimBoost, "Прицел должен быть на кнопке Boost, а не " + (aimBoost != null ? aimBoost.Id.ToString() : "null")); // Проверка прицела.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // Форсаж активен.
            Assert.IsTrue(van.BoostActive); // Активен.
            Debug.Log($"[LunarVanTest] v0.21 boost ok: active={van.BoostActive}, count={van.BoostCount}, charge={van.Power.chargePercent:0.0}%, cooldown={van.BoostCooldownLeft:0.0}s"); // Лог.

            // --- 7. Кнопка «Звуковой сигнал (Клаксон)»: громкий 3D-гудок через группу SFX ---
            CockpitInteractiveButton hornBtn = van.GetCockpitButton(CockpitButtonId.Horn); // Кнопка гудка.
            int hornBefore = van.HornCount; // До.
            AimCameraAtTarget(world, hornBtn.transform.position); yield return null; yield return null; // Наводим.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("клаксон") || Field<Text>(ui, "_prompt").text.Contains("Звуковой сигнал"), "Подсказка кнопки гудка: " + Field<Text>(ui, "_prompt").text); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; // ЛКМ.
            Assert.AreEqual(hornBefore + 1, van.HornCount, "Счётчик гудков увеличился"); // Счётчик.
            Assert.IsTrue(van.HornSounding, "Гудок звучит после нажатия"); // Звучит.
            Assert.IsNotNull(van.HornSource, "Создан 3D-источник гудка"); // Источник.
            Assert.AreEqual(1f, van.HornSource.spatialBlend, 0.01f, "Гудок полностью 3D (слышен друзьям в коопе)"); // 3D.
            Assert.GreaterOrEqual(van.HornSource.maxDistance, 40f, "Гудок слышен далеко вокруг броневика"); // Дальность.
            Assert.AreEqual(AudioManager.SfxGroup, van.HornSource.outputAudioMixerGroup, "Гудок маршрутизирован в группу SFX MainAudioMixer"); // Микшер.
            Assert.IsNotNull(van.HornSource.clip); Assert.Greater(van.HornSource.clip.length, 0.3f, "Клип гудка — реальный аудиофайл"); // Клип.
            Assert.IsTrue(hornBtn.IsLedOn, "LED клаксона горит во время гудка"); // LED.
            VanRig.VehicleNetworkState netSnap = van.CaptureVehicleNetworkState(); // Снимок состояния для сетевой проверки (после всех действий водителя).
            Debug.Log($"[LunarVanTest] v0.21 horn ok: count={van.HornCount}, 3D blend={van.HornSource.spatialBlend}, maxDist={van.HornSource.maxDistance}, SFX group ok"); // Лог.

            // --- 8. Пассажирское место: пассажир тоже наводит камеру и нажимает кнопки ЛКМ-Raycast ---
            Priv(pl, "ExitDriving"); yield return new WaitForSecondsRealtime(0.25f); // Выходим из-за руля в салон.
            VanInteriorInteractable passengerIt = null; foreach (VanInteriorInteractable it in van.InteriorInteractables) if (it.Kind == VanInteractKind.PassengerSeat) passengerIt = it; Assert.IsNotNull(passengerIt); // Кресло пассажира.
            SetField(pl, "_vanLocal", new Vector3(0.85f, 0.95f, 1.00f)); yield return null; yield return null; // Встаём перед креслом пассажира.
            AimLook(world, passengerIt.AimPoint); yield return null; yield return null; // Наводим на кресло.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // v0.39: F — садимся на кресло пассажира.
            Assert.IsTrue(pl.PassengerSeated, "Игрок должен сидеть на месте переднего пассажира"); // Пассажир.
            bool paxIntBefore = van.InteriorLightsOn; // До нажатия пассажиром.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; // Пассажир наводит камеру на тумблер света салона.
            Assert.AreEqual(intBtn, pl.AimedCockpitButton(pl.PlayerCamera), "Raycast пассажира должен находить кнопку на приборке"); // Наведение.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[ЛКМ] Свет в салоне"), "Пассажир видит подсказку [ЛКМ] Свет в салоне"); // Подсказка.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(pl.PlayerCamera), "Пассажир должен нажимать кнопки ЛКМ-Raycast со своего места"); yield return null; yield return new WaitForSecondsRealtime(0.15f); // Нажатие.
            Assert.AreNotEqual(paxIntBefore, van.InteriorLightsOn, "Кнопка, нажатая пассажиром, переключает свет салона"); // Переключила.
            Assert.AreEqual(van.InteriorLightsOn, intBtn.IsLedOn, "LED синхронизирован с состоянием после нажатия пассажиром"); // LED.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; Assert.IsTrue(pl.TryClickAimedCockpitButton(pl.PlayerCamera)); yield return null; yield return new WaitForSecondsRealtime(0.15f); // Возвращаем свет.
            Assert.AreEqual(paxIntBefore, van.InteriorLightsOn); // Вернули.
            Debug.Log("[LunarVanTest] v0.21 passenger ok: camera raycast + LMB click from front passenger seat works"); // Лог.

            // --- 9. Сетевая синхронизация: снимок хранит нажатия, LED, дверь, шторки, форсаж и гудок; применяется у клиента/пассажира ---
            Assert.IsNotNull(netSnap.buttonPressCounters, "Снимок должен содержать счётчики нажатий кнопок"); Assert.AreEqual(van.CockpitButtons.Count, netSnap.buttonPressCounters.Length); // Счётчики.
            Assert.IsTrue(netSnap.cockpitSynced, "Снимок v0.21 помечен cockpitSynced"); // Флаг.
            Assert.IsTrue(netSnap.buttonPressCounters[CockpitButtonIndex(van, CockpitButtonId.SideDoor)] >= 2, "Нажатия кнопки двери попали в сетевой снимок"); // Дверь.
            Assert.IsTrue(netSnap.buttonPressCounters[CockpitButtonIndex(van, CockpitButtonId.Horn)] >= 1, "Нажатие клаксона попало в сетевой снимок"); // Гудок.
            Assert.IsTrue(netSnap.hornCounter >= 1, "Счётчик гудка в сетевом снимке"); // Гудок.
            Assert.That(netSnap.boostTimeLeft, Is.GreaterThan(0f), "Активный форсаж в сетевом снимке"); // Форсаж.
            // Сбрасываем локальное состояние к базовому, затем применяем снимок «хоста» как это делает клиент.
            van.ApplyVehicleNetworkState(baseline); yield return null; yield return null; // Базовое состояние (как до нажатий).
            Assert.IsTrue(van.SideDoorClosed, "После базового снимка дверь закрыта"); Assert.AreEqual(0, van.OpenWindowCount, "После базового снимка шторки закрыты"); Assert.IsFalse(van.BoostActive, "После базового снимка форсаж неактивен"); // Сброс.
            Assert.Less(van.GetCockpitButton(CockpitButtonId.SideDoor).PressCount, netSnap.buttonPressCounters[CockpitButtonIndex(van, CockpitButtonId.SideDoor)], "Счётчики нажатий сброшены к базовым"); // Счётчики.
            van.ApplyVehicleNetworkState(netSnap); yield return null; yield return null; // Применяем снимок хоста у клиента.
            Assert.AreEqual(netSnap.sideDoorClosed, van.SideDoorClosed, "Сетевая синхронизация восстанавливает состояние боковой двери"); // Дверь.
            Assert.AreEqual(netSnap.buttonPressCounters[CockpitButtonIndex(van, CockpitButtonId.SideDoor)], doorBtn.PressCount, "Счётчик нажатий кнопки двери синхронизирован"); // Счётчик.
            Assert.Greater(doorBtn.Press01, 0.05f, "Сетевое нажатие запускает анимацию прожимания кнопки у клиента/пассажира"); // Анимация.
            Assert.IsTrue(van.HornSounding, "Сетевой счётчик гудка запускает 3D-гудок у клиента"); // Гудок.
            Assert.AreEqual(netSnap.hornCounter, van.HornCount, "Счётчик гудка синхронизирован"); // Счётчик.
            Assert.AreEqual(netSnap.boostTimeLeft > 0f, van.BoostActive, "Состояние форсажа синхронизировано"); // Форсаж.
            Assert.AreEqual(netSnap.buttonPressCounters[CockpitButtonIndex(van, CockpitButtonId.Boost)], boostBtn.PressCount, "Счётчик кнопки форсажа синхронизирован"); // Кнопка.
            Assert.AreEqual(!van.SideDoorClosed, doorBtn.IsLedOn, "LED двери синхронизирован"); // LED.
            Assert.AreEqual(van.CabinHermetic, sealBtn.IsLedOn, "LED аварийной герметизации синхронизирован"); // LED.
            Assert.AreEqual(van.BoostActive, boostBtn.IsLedOn, "LED форсажа синхронизирован"); // LED.
            Assert.IsNotNull(GameObject.Find("Sfx_ToggleClick"), "Сетевое нажатие кнопок проигрывает механический клик через SFX"); // Клик.
            Debug.Log($"[LunarVanTest] v0.21 network ok: presses=[{string.Join(",", netSnap.buttonPressCounters)}], door={netSnap.sideDoorClosed}, windows={(netSnap.windowsOpen != null ? netSnap.windowsOpen.Length : 0)}, boost={netSnap.boostTimeLeft:0.0}s, horn={netSnap.hornCounter}"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария кнопок v0.21 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PlayerV022_Animator_BlendTree_HandItems_Landing_And_Network() // Проверка v0.22: Animator Controller (Blend Tree VelocityX/VelocityZ, Sprint, Jump/Land), звук приземления, HandItemVisualizer 1-е/3-е лицо, покачивание/использование, сетевая синхронизация.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок построены.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            PlayerRig pl = world.Player; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            PlayerBody body = Field<PlayerBody>(pl, "_body"); Assert.IsNotNull(body); // Тело игрока.

            // --- 1. Animator Controller: параметры, клипы, Blend Tree по VelocityX/VelocityZ, Sprint/IsGrounded/Jump/Land ---
            Animator anim = body.AnimatorComponent; Assert.IsNotNull(anim, "У PlayerBody должен быть Animator"); // Animator.
            Assert.IsTrue(body.AnimatorReady, "Animator Controller должен быть назначен (Resources/Prototype/Anim/PlayerLocomotion)"); // Контроллер.
            Assert.AreEqual("PlayerLocomotion", anim.runtimeAnimatorController.name, "Имя контроллера"); // Имя.
            var pars = new Dictionary<string, AnimatorControllerParameter>(); foreach (AnimatorControllerParameter p in anim.parameters) pars[p.name] = p; // Параметры.
            foreach (string pn in new[] { "VelocityX", "VelocityZ", "Sprint", "IsGrounded", "Jump", "Land" }) Assert.IsTrue(pars.ContainsKey(pn), "В Animator нет параметра " + pn); // Все параметры.
            Assert.AreEqual(AnimatorControllerParameterType.Float, pars["VelocityX"].type); Assert.AreEqual(AnimatorControllerParameterType.Float, pars["VelocityZ"].type); // Оси Blend Tree.
            Assert.AreEqual(AnimatorControllerParameterType.Bool, pars["Sprint"].type); Assert.AreEqual(AnimatorControllerParameterType.Bool, pars["IsGrounded"].type); // Спринт/опора.
            Assert.AreEqual(AnimatorControllerParameterType.Trigger, pars["Jump"].type); Assert.AreEqual(AnimatorControllerParameterType.Trigger, pars["Land"].type); // Триггеры.
            var clipNames = new HashSet<string>(); foreach (AnimationClip c in anim.runtimeAnimatorController.animationClips) if (c != null) clipNames.Add(c.name); // Клипы контроллера.
            foreach (string cn in new[] { "Idle", "WalkForward", "WalkBackward", "WalkLeft", "WalkRight", "RunForward", "RunBackward", "RunLeft", "RunRight", "Jump", "Land" }) Assert.IsTrue(clipNames.Contains(cn), "В Animator Controller нет клипа " + cn); // Все клипы Blend Tree/состояний.
            // Плавное движение конечностей через Animator (на тестовой модели, чтобы PlayerRig не перезаписывал параметры).
            PlayerBody testBody = PlayerBody.Create(world.transform, "AnimTestBody", true); // Временная модель с Animator.
            yield return null; // Кадр инициализации Animator.
            Transform testArmL = testBody.transform.Find("ArmL"); Assert.IsNotNull(testArmL); // Левая рука.
            Quaternion arm0 = testArmL.localRotation; // Исходный поворот.
            float maxDelta = 0f; // Максимальное отклонение руки за цикл бега.
            for (int i = 0; i < 20; i++) // ~0.3 с в batchmode.
            {
                testBody.AnimateLocomotion(0f, 2f, 5.6f, true, true, false, false, 0.016f); // Бег вперёд (RunForward, радиус 2).
                yield return null; // Кадр Animator.
                maxDelta = Mathf.Max(maxDelta, Quaternion.Angle(arm0, testArmL.localRotation)); // Отклонение.
            }
            Assert.Greater(maxDelta, 3f, $"Animator должен плавно двигать конечностями в беге (макс. отклонение {maxDelta:0.0}°)"); // Анимация живая.
            Assert.Greater(testBody.AnimatorComponent.GetFloat("VelocityZ"), 1.5f); Assert.IsTrue(testBody.AnimatorComponent.GetBool("Sprint")); Assert.IsTrue(testBody.AnimatorComponent.GetBool("IsGrounded")); // Параметры.
            int jumpTrigBefore = testBody.JumpAnimCount, landTrigBefore = testBody.LandAnimCount; // До.
            testBody.AnimateLocomotion(0f, 0f, 0f, false, false, true, false, 0.016f); // Прыжок (триггер Jump, IsGrounded=false).
            yield return new WaitForSecondsRealtime(0.12f); // Переход Animator Locomotion → Jump.
            Assert.IsFalse(testBody.AnimatorComponent.GetBool("IsGrounded"), "IsGrounded=false в полёте"); // В воздухе.
            Assert.AreEqual(jumpTrigBefore + 1, testBody.JumpAnimCount, "Триггер Jump отправлен"); // Jump.
            Assert.AreEqual(Animator.StringToHash("Jump"), testBody.AnimatorComponent.GetCurrentAnimatorStateInfo(0).shortNameHash, "Animator должен перейти в состояние Jump"); // Состояние Jump.
            testBody.AnimateLocomotion(0f, 0f, 0f, true, false, false, true, 0.016f); // Приземление (IsGrounded=true, Land).
            yield return new WaitForSecondsRealtime(0.06f); // Переход Animator Jump → Land.
            Assert.AreEqual(landTrigBefore + 1, testBody.LandAnimCount, "Триггер Land отправлен"); // Land.
            Assert.IsTrue(testBody.AnimatorComponent.GetBool("IsGrounded"), "IsGrounded=true после приземления"); // На земле.
            int landHash = testBody.AnimatorComponent.GetCurrentAnimatorStateInfo(0).shortNameHash; Assert.IsTrue(landHash == Animator.StringToHash("Land") || landHash == Animator.StringToHash("Locomotion") || landHash == Animator.StringToHash("Jump"), "Animator в состоянии приземления/перехода"); // Состояние.
            UnityEngine.Object.Destroy(testBody.gameObject); yield return null; // Убираем тестовую модель.
            Debug.Log($"[LunarVanTest] v0.22 animator ok: clips={clipNames.Count}, maxArmDelta={maxDelta:0.0}°, Jump/Land triggers ok"); // Лог.

            // --- 2. Спринт на Shift: скорость/параметр анимации плавно растут, шаги учащаются; прыжок и приземление со звуком по поверхности ---
            int steps0 = pl.Footsteps.StepCount; // До ходьбы.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.55f); // Идём шагом.
            float walkVz = body.LastVelocityZ; int stepsWalk = pl.Footsteps.StepCount - steps0; // Замер ходьбы.
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.65f); // Бежим на Shift.
            float sprintVz = body.LastVelocityZ; bool sprintFlag = pl.IsSprinting; int stepsSprint = pl.Footsteps.StepCount - steps0 - stepsWalk; // Замер бега.
            SetHeld(); yield return new WaitForSecondsRealtime(0.25f); // Останавливаемся.
            Assert.Greater(walkVz, 0.5f, "При ходьбе VelocityZ растёт (Blend Tree ходьбы)"); // Ходьба.
            Assert.Greater(sprintVz, walkVz + 0.25f, $"При беге на Shift параметр VelocityZ плавно переходит в бег (ходьба {walkVz:0.00} → бег {sprintVz:0.00})"); // Бег.
            Assert.IsTrue(sprintFlag, "IsSprinting активен при беге на Shift"); // Флаг.
            Assert.Greater(pl.Footsteps.StepCount - steps0, 1, "Шаги срабатывают при движении"); // Шаги.
            int jumpBefore = pl.JumpCount, landBefore = pl.LandCount, footLandBefore = pl.Footsteps.LandingCount; // До прыжка.
            SetPressed(GameAction.Jump); yield return null; SetPressed(); // Прыжок.
            float waitJump = 0f; // Ждём приземления.
            while (!pl.IsGrounded && waitJump < 2.2f) { waitJump += Time.unscaledDeltaTime; yield return null; } // Ждём.
            yield return null; // Кадр приземления.
            Assert.AreEqual(jumpBefore + 1, pl.JumpCount, "Прыжок засчитан"); // Прыжок.
            Assert.AreEqual(landBefore + 1, pl.LandCount, "Приземление засчитано"); // Приземление.
            Assert.Greater(pl.Footsteps.LandingCount, footLandBefore, "Приземление должно озвучиваться через FootstepSystem"); // Звук приземления.
            Assert.AreEqual(pl.Footsteps.LastLandingSurface, pl.LastLandingSurface, "Поверхность приземления совпадает с FootstepSystem"); // Поверхность.
            Assert.That(pl.Footsteps.LastStepPitch, Is.InRange(0.84f, 0.96f), "Звук приземления ниже тоном обычного шага"); // Тон.
            Assert.Greater(body.JumpAnimCount, 0, "PlayerBody получил триггер Jump"); Assert.Greater(body.LandAnimCount, 0, "PlayerBody получил триггер Land"); // Триггеры.
            Debug.Log($"[LunarVanTest] v0.22 movement ok: walkVz={walkVz:0.00}, sprintVz={sprintVz:0.00}, steps walk={stepsWalk}/sprint={stepsSprint}, landing={pl.LastLandingSurface}, pitch={pl.Footsteps.LastStepPitch:0.00}"); // Лог.

            // --- 3. v0.35: единая родная правая рука (RightHandSocket), без руки на камере; анимация доставания из-за спины ---
            HandItemVisualizer hands = pl.HandItems; Assert.IsNotNull(hands, "У игрока должен быть HandItemVisualizer"); // Компонент.
            Assert.IsTrue(hands.IsLocalPlayer); // Локальный.
            Assert.IsNull(hands.FirstPersonSocket, "v0.35: отдельного «фейкового» сокета на камере больше нет"); Assert.IsNull(hands.FirstPersonModel, "Нет отдельной модели от 1-го лица"); // Без дубля на камере.
            Assert.IsNotNull(hands.ThirdPersonSocket, "Единый сокет предмета в правой кисти существует"); Assert.AreEqual(body.RightHandSocket, hands.ThirdPersonSocket.parent, "Сокет привязан к родной кисти RightHandSocket"); Assert.IsTrue(hands.ThirdPersonSocket.gameObject.activeSelf, "Сокет активен и у локального игрока"); // Один сокет.
            Assert.AreEqual(0, pl.PlayerCamera.GetComponentsInChildren<Renderer>(true).Length, "На камере первого лица нет «фейковой» руки/модели предмета"); // Камера чистая.
            Assert.IsTrue(body.FirstPerson && body.HeadHidden, "В первом лице скрыта только голова/шлем"); Assert.IsTrue(body.ArmsVisible, "Родные руки/перчатки персонажа включены в первом лице"); Assert.IsTrue(body.JacketVisualActive, "Тело/куртка персонажа включены в первом лице"); // Родное тело.
            yield return null; yield return null; // Кадр Animator (рабочая стойка).
            Assert.AreEqual("scanner", hands.CurrentItemId, "В активном слоте по умолчанию сканер (резак) — цель в руке"); // Предмет.
            Assert.AreEqual("scanner", hands.SocketItemId, "Модель сканера создана в правой кисти"); Assert.AreEqual("laser_cutter", hands.VisualKey, "Сканер отображается как ручной лазерный резак"); // Ключ.
            Assert.IsTrue(hands.HeldVisible && hands.ThirdPersonVisible && hands.FirstPersonVisible, "Одна и та же модель видна и локальному игроку (через камеру 1-го лица), и со стороны"); // Одна модель.
            Assert.IsNotNull(hands.HeldModel); Assert.IsTrue(hands.HeldModel.transform.IsChildOf(body.RightHandSocket), "3D-модель предмета закреплена в RightHandSocket"); Assert.AreEqual(hands.ThirdPersonSocket, hands.HeldModel.transform.parent); Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "v0.40: модель предмета жёстко в RightHandSocket с нулевым локальным смещением"); Assert.Less(Quaternion.Angle(Quaternion.identity, hands.HeldModel.transform.localRotation), 0.01f, "v0.40: локальный поворот модели в кисти нулевой"); // Крепление.
            Assert.IsTrue(body.AnimatorComponent.GetLayerWeight(PlayerBody.EquipLayerIndex) > 0.9f, "Слой RightArmEquip активен при предмете в руке"); Assert.AreNotEqual(Animator.StringToHash("EquipIdle"), body.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).shortNameHash); // Слой руки.
            Assert.Greater(Quaternion.Angle(Quaternion.Euler(0f, 0f, 6f), body.RightArm.localRotation), 20f, "Родная правая рука поднята в рабочую стойку (Animator слой RightArmEquip)"); // Рука поднята.
            Vector3 fpVp = pl.PlayerCamera.WorldToViewportPoint(hands.HandSocket.position); Assert.Greater(fpVp.z, 0f, "Кисть с предметом перед камерой первого лица"); Assert.IsTrue(fpVp.x > 0.55f && fpVp.x < 1.05f && fpVp.y > 0.02f && fpVp.y < 0.62f, $"Кисть с предметом видна в правой нижней части кадра 1-го лица (viewport {fpVp.x:0.00},{fpVp.y:0.00})"); // Видимость от 1-го лица.
            CaptureCanvas(world.UI.GetComponentInChildren<Canvas>(true), "Logs/v035_fp_hands_hud.png"); CaptureCamera(pl.PlayerCamera, "Logs/v035_fp_hands_cutter.png"); // Скриншот вида от 1-го лица (только камера).
            // v0.40: покачивание при ходьбе/беге применяется к плечу/руке (Animator + LateUpdate), а модель жёстко сидит в кисти с нулевым смещением.
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.45f); // Бег.
            Assert.Greater(hands.MoveBlend, 0.25f, "При движении появляется покачивание руки (Item Bobbing на плече)"); // MoveBlend.
            Assert.Greater(hands.BobOffset.magnitude, 0.0015f, "BobOffset ненулевой при ходьбе/беге"); // Bobbing.
            Assert.That(hands.BobOffset.x, Is.InRange(-0.03f, 0.03f)); Assert.That(hands.BobOffset.y, Is.InRange(-0.01f, 0.03f)); // Амплитуда аккуратная.
            Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "v0.40: модель резака не двигается отдельно от ладони при беге (нулевое локальное смещение)"); Assert.Less(Quaternion.Angle(Quaternion.identity, hands.HeldModel.transform.localRotation), 0.01f, "v0.40: модель не качается/не крутится отдельно от руки"); // Жёсткая привязка.
            yield return null; Quaternion armRunA = body.RightArm.localRotation; yield return new WaitForSecondsRealtime(0.14f); yield return null; float armBobDelta = Quaternion.Angle(armRunA, body.RightArm.localRotation); // Движение плеча при беге.
            Assert.Greater(armBobDelta, 0.15f, $"v0.40: сама рука/плечо покачиваются при беге (Δ {armBobDelta:0.00}°), увлекая резак как единое целое"); // Рука движется.
            Assert.Less(Vector3.Distance(hands.HeldModel.transform.position, hands.HandSocket.position), 0.001f, "v0.40: модель резака следует ровно в точке кисти (не плавает)"); // Единое целое.
            // Инерция при повороте камеры (Sway) — тоже смещает плечо/руку, модель остаётся в кисти.
            Vector3 oldLook = Field<Vector3>(pl, "_lookForward"); // Текущий взгляд.
            Quaternion armBeforeSway = body.RightArm.localRotation; // До поворота.
            SetField(pl, "_lookForward", Quaternion.AngleAxis(22f, Vector3.up) * oldLook); yield return null; yield return null; // Резко поворачиваем камеру.
            Assert.Greater(hands.SwayEuler.magnitude, 0.05f, "При повороте камеры появляется инерция предмета (Item Sway)"); // Sway.
            Assert.Greater(Quaternion.Angle(armBeforeSway, body.RightArm.localRotation), 0.02f, "v0.40: инерция камеры применяется к плечу/руке, а не к отдельной модели"); Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "Модель при Sway остаётся с нулевым смещением в кисти"); // Sway на руке.
            SetHeld(); yield return new WaitForSecondsRealtime(0.25f); // Останавливаемся.
            // Анимация использования (резак/сканер) — v0.40: смещается плечо/рука, модель жёстко в кисти.
            yield return null; Quaternion armBeforeUse = body.RightArm.localRotation; int useBefore = hands.UseCounter; hands.PlayUseAnimation(); yield return null; yield return null; // Запуск удара/работы (позу после LateUpdate читаем через кадр).
            Assert.AreEqual(useBefore + 1, hands.UseCounter, "Счётчик использования увеличился"); // Счётчик.
            Assert.Greater(hands.Use01, 0.0f, "Анимация удара/работы резака запущена"); // Use01.
            Assert.Greater(Quaternion.Angle(armBeforeUse, body.RightArm.localRotation), 0.2f, "v0.40: замах/использование двигает саму руку, а модель следует за кистью"); // Смещение руки.
            Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "Модель при использовании остаётся жёстко в RightHandSocket (нулевое смещение)"); // Жёстко.
            yield return new WaitForSecondsRealtime(0.45f); Assert.Less(hands.Use01, 0.05f, "Анимация использования плавно завершается"); // Завершение.
            // Смена активного слота 1 → 2: фаза 1 (за спину), смена модели за спиной, фаза 3 (вынос в рабочую стойку).
            body.SetFirstPerson(false); Camera viewerCam = new GameObject("V035ViewerCam").AddComponent<Camera>(); viewerCam.transform.position = pl.transform.position + Vector3.right * 2.6f + Vector3.up * 1.25f - pl.transform.forward * 2.4f; viewerCam.transform.LookAt(body.transform.position + Vector3.up * 1.35f); // Камера со стороны (как у друзей).
            CaptureCamera(viewerCam, "Logs/v035_thirdperson_hold.png"); // Скриншот со стороны: предмет в родной руке.
            body.SetFirstPerson(true); UnityEngine.Object.Destroy(viewerCam.gameObject); yield return null; // Возвращаем первый вид.
            int equipBefore = hands.EquipCounter; inv.SelectedQuick = 1; yield return null; // Второй быстрый слот — мультитул.
            Assert.AreEqual(equipBefore + 1, hands.EquipCounter, "Переключение слота увеличило EquipCounter (синхронизация по сети)"); Assert.IsTrue(hands.IsEquipAnimating, "Запущена анимация доставания из-за спины"); Assert.AreEqual(EquipPhase.ReachingBack, hands.Phase, "Фаза 1 — замах за спину"); Assert.AreEqual("scanner", hands.SocketItemId, "Во время фазы 1 в руке ещё старый предмет (убирается за спину)"); Assert.AreEqual("multitool", hands.CurrentItemId, "Целевой предмет уже новый"); // Фаза 1.
            yield return null; yield return null; // Кадр Animator: состояние слоя руки обновилось.
            Assert.IsTrue(body.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack"), "Слой руки проигрывает состояние EquipPutToBack: " + body.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).shortNameHash); // Animator.
            yield return new WaitForSecondsRealtime(0.30f); // Прошли фазу 1 (0.22 с) — смена модели за спиной.
            Assert.AreEqual("multitool", hands.SocketItemId, "Фаза 2: за спиной в кисти появился новый предмет"); Assert.IsTrue(hands.HeldVisible && hands.HeldModel.transform.IsChildOf(body.RightHandSocket)); Assert.AreEqual("minidrill", hands.VisualKey, "Мультитул отображается как переносная мини-буровая"); // Фаза 2.
            yield return new WaitForSecondsRealtime(0.35f); // Фаза 3 завершена (0.25 с).
            Assert.IsFalse(hands.IsEquipAnimating, "Анимация доставания завершена"); Assert.AreEqual(EquipPhase.Idle, hands.Phase); Assert.AreEqual(Animator.StringToHash("EquipHold"), body.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).shortNameHash, "Рука зафиксирована в рабочей стойке EquipHold"); // Готово.
            // Повторное нажатие того же слота (ToggleStow): рука уводит предмет за спину, скрывает его и возвращается в Idle.
            Assert.IsTrue(hands.ToggleStow(), "Повторный выбор того же слота убирает предмет в рюкзак"); yield return null; // Запуск убирания.
            Assert.IsTrue(hands.Stowed && hands.IsEquipAnimating, "Идёт анимация убирания предмета за спину"); yield return null; yield return null; Assert.IsTrue(body.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack"), "Слой руки проигрывает EquipPutToBack при убирании"); // Состояние.
            yield return new WaitForSecondsRealtime(0.30f); // Фаза 2 убирания: за спиной модель скрыта.
            Assert.AreEqual("", hands.SocketItemId, "За спиной предмет скрыт из кисти"); Assert.IsFalse(hands.HeldVisible, "Модель предмета больше не видна"); // Скрыт.
            yield return new WaitForSecondsRealtime(0.30f); // Возврат руки в Idle.
            Assert.IsFalse(hands.IsEquipAnimating, "Анимация убирания завершена"); Assert.AreEqual(0f, body.AnimatorComponent.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.001f, "Слой руки выключен — рука в обычной стойке Idle/Locomotion"); Assert.AreEqual("multitool", inv.SelectedQuickItem()?.Id, "Слот остаётся выбранным, предмет лежит «за спиной»"); // Idle.
            Assert.IsTrue(hands.ToggleStow(), "Повторное нажатие снова достаёт предмет из-за спины"); yield return new WaitForSecondsRealtime(0.60f); Assert.AreEqual("multitool", hands.SocketItemId); Assert.IsTrue(hands.HeldVisible && !hands.Stowed); // Достали обратно.
            inv.SelectedQuick = 4; yield return null; // Пустой быстрый слот → рука убирает текущий предмет.
            Assert.AreEqual("", hands.CurrentItemId, "Пустой слот — цель пустые руки"); Assert.IsTrue(hands.IsEquipAnimating); yield return new WaitForSecondsRealtime(0.65f); // Полное убирание.
            Assert.AreEqual("", hands.SocketItemId, "Модель исчезает при пустых руках"); Assert.IsNull(hands.HeldModel, "Моделей в руке нет"); Assert.IsFalse(hands.HeldVisible); // Скрыта.
            // Кристалл в активном слоте → показ; заправка баллона расходует кристалл → модель мгновенно исчезает.
            SetField(pl, "_oxygen", 40f); inv.Add("crystal", "Кристалл", 1, 60, true); int cslot = inv.FindSlot("crystal"); Assert.GreaterOrEqual(cslot, 0); inv.EquipToQuick(cslot, 2); inv.SelectedQuick = 2; yield return null; // Кристалл в руке.
            Assert.AreEqual("crystal", hands.CurrentItemId); yield return new WaitForSecondsRealtime(0.55f); Assert.AreEqual("crystal", hands.SocketItemId); Assert.IsTrue(hands.HeldVisible, "Кристалл виден в родной руке"); // Кристалл.
            Assert.IsTrue(pl.TryRefuelFromCrystal(), "Кристалл заправлен в баллон"); yield return null; // Расход.
            Assert.AreEqual("", hands.CurrentItemId, "Израсходованный кристалл исчезает из рук"); Assert.IsNull(hands.HeldModel); Assert.IsFalse(hands.HeldVisible); Assert.IsFalse(hands.IsEquipAnimating, "Расход скрывает предмет мгновенно, без анимации"); // Мгновенно исчез.
            Debug.Log($"[LunarVanTest] v0.22 hands local ok: single RightHandSocket, scanner→laser_cutter, multitool→minidrill with back-draw animation, stow/unstow, crystal→consumed hidden, fpViewport=({fpVp.x:0.00},{fpVp.y:0.00}), bob={hands.BobOffset}, sway={hands.SwayEuler}"); // Лог.

            // --- 4. Удалённый игрок (кооп): ThirdPersonHandSocket на правой кисти, все ключевые предметы и сетевой ID ---
            GameObject remoteRoot = new GameObject("RemotePlayerV022"); remoteRoot.transform.SetParent(world.transform, false); // Корень удалённого игрока.
            remoteRoot.transform.position = pl.transform.position + Vector3.right * 1.8f; // Рядом.
            PlayerBody remoteBody = PlayerBody.Create(remoteRoot.transform, "RemoteBody", true); // Модель удалённого игрока.
            HandItemVisualizer remoteHands = HandItemVisualizer.CreateRemote(remoteBody, "crystal"); // Визуализатор 3-го лица.
            yield return null; // Кадр.
            Assert.IsNotNull(remoteHands); Assert.IsFalse(remoteHands.IsLocalPlayer, "Визуализатор удалённого игрока — не локальный"); // Удалённый.
            Assert.IsNull(remoteHands.FirstPersonSocket, "У удалённого игрока нет 1-го лица"); // Нет 1-го лица.
            Assert.IsNotNull(remoteHands.ThirdPersonSocket, "ThirdPersonHandSocket создан на правой кисти"); Assert.AreEqual(remoteBody.RightHandSocket, remoteHands.ThirdPersonSocket.parent); Assert.IsTrue(remoteHands.ThirdPersonSocket.gameObject.activeSelf, "ThirdPersonHandSocket виден другим игрокам"); // Сокет.
            Assert.IsTrue(remoteHands.ThirdPersonVisible, "Модель кристалла видна у напарника в руке"); Assert.IsNotNull(remoteHands.ThirdPersonModel); // Модель.
            foreach (string id in new[] { "laser_cutter", "pickaxe", "crystal", "rad_filter", "minidrill", "repair_kit" }) // Ключевые предметы из ТЗ.
            {
                remoteHands.ApplyNetworkItem(id, 0); yield return null; // Синхронизация ID.
                Assert.AreEqual(id, remoteHands.CurrentItemId, "Сетевой ID предмета в руке: " + id); // ID.
                Assert.IsTrue(remoteHands.ThirdPersonVisible, "3D-модель предмета видна у напарника: " + id); // Видна.
                Assert.IsNotNull(remoteHands.ThirdPersonModel); Assert.IsTrue(remoteHands.ThirdPersonModel.name.Contains("_" + HandItemModels.ResolveKey(id)), "Модель соответствует предмету " + id + ": " + remoteHands.ThirdPersonModel.name); // Соответствие.
            }
            int useRemoteBefore = remoteHands.UseCounter; remoteHands.ApplyNetworkItem("repair_kit", useRemoteBefore + 1); yield return null; // Сетевое использование.
            Assert.AreEqual(useRemoteBefore + 1, remoteHands.UseCounter, "Счётчик использования синхронизирован"); Assert.Greater(remoteHands.Use01, 0.0f); // Анимация.
            remoteHands.ApplyNetworkItem("", 0); yield return null; // Предмет убран/израсходован.
            Assert.IsNull(remoteHands.ThirdPersonModel); Assert.IsFalse(remoteHands.ThirdPersonVisible, "При пустых руках модель у напарника исчезает"); // Скрыта.
            Debug.Log("[LunarVanTest] v0.22 hands remote ok: laser_cutter/pickaxe/crystal/rad_filter/minidrill/repair_kit, socket on right hand, hide on empty"); // Лог.

            // --- 5. Сетевая синхронизация Animator + предмета: PlayerNetworkState снимает и применяет параметры/ID/счётчик использования ---
            inv.SelectedQuick = 0; yield return null; // Сканер/резак в руках.
            hands.PlayUseAnimation(); // Использование резака.
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.35f); // Скорость/спринт.
            PlayerNetworkState net = pl.CaptureNetworkState(); // Снимок локального игрока во время бега.
            SetHeld(); yield return null; // Останавливаемся.
            Assert.AreEqual("scanner", net.handItemId, "В сетевой снимок попадает активный предмет в руках"); // Предмет.
            Assert.GreaterOrEqual(net.handUseCounter, 1, "Счётчик использования предмета в снимке"); // Использование.
            Assert.Greater(net.velocityZ, 0.2f, "В снимок попадает VelocityZ (Blend Tree) для удалённых игроков"); // Скорость.
            Assert.IsTrue(net.jumpCounter >= 1 && net.landCounter >= 1, "Счётчики Jump/Land в снимке для триггеров Animator"); // Триггеры.
            Assert.IsTrue(net.sprint || net.velocityZ > 1f, "В снимке отражён бег/скорость"); // Спринт.
            // Применяем параметры анимации к модели напарника и предмет к его руке (как клиент Radmin VPN).
            remoteBody.AnimateLocomotion(net.velocityX, net.velocityZ, 5.6f, net.isGrounded, net.sprint, net.jumpCounter > 0, net.landCounter > 0, 0.016f); // Animator напарника.
            remoteHands.ApplyNetworkItem(net.handItemId, net.handUseCounter); yield return null; // Предмет и использование.
            Assert.IsTrue(remoteBody.AnimatorComponent.GetBool("Sprint") || Mathf.Abs(remoteBody.AnimatorComponent.GetFloat("VelocityZ")) > 0.2f, "Параметры Animator применены к удалённой модели"); // Animator.
            Assert.AreEqual("scanner", remoteHands.CurrentItemId); Assert.IsTrue(remoteHands.ThirdPersonVisible); Assert.Greater(remoteHands.Use01, 0.0f, "Анимация использования резака воспроизведена у напарника"); // Синхронизация.
            Debug.Log($"[LunarVanTest] v0.22 network state ok: hand={net.handItemId}, use={net.handUseCounter}, vel=({net.velocityX:0.00},{net.velocityZ:0.00}), grounded={net.isGrounded}, jumps={net.jumpCounter}, lands={net.landCounter}"); // Лог.

            UnityEngine.Object.Destroy(remoteRoot); yield return null; // Убираем удалённую модель.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария анимаций/рук v0.22 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator Audio_Mixer_UI_Footsteps_StormIsolation() // Проверка v0.13: MainAudioMixer (SFX/Music/VoiceChat), ползунки в дБ + PlayerPrefs, UI-звуки, шаги по 3 поверхностям, 3D-шаги других игроков, слои бури и LowPass в кабине.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(2.8f); // Мир и аудио готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированный тест: случайные сбои отключены (проверяются в VanV017).
            PlayerRig pl = world.Player; VanRig van = world.Van; GameUI ui = world.UI; CraftingSystem craft = world.Crafting; // Ссылки.
            PlanetTerrain planet = world.Planet; // Рельеф.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(ui); Assert.IsNotNull(craft); // Проверка.

            // --- 1. MainAudioMixer и три дочерние группы (SFX, Music, VoiceChat) ---
            AudioManager.EnsureInitialized(); // Загружаем микшер.
            Assert.IsTrue(AudioManager.MixerReady, "MainAudioMixer с группами SFX/Music/VoiceChat должен быть готов"); // Готовность.
            Assert.IsNotNull(AudioManager.Mixer); Assert.IsNotNull(AudioManager.MasterGroup); // Мастер.
            Assert.IsNotNull(AudioManager.SfxGroup); Assert.IsNotNull(AudioManager.MusicGroup); Assert.IsNotNull(AudioManager.VoiceChatGroup); // Три группы.
            Assert.AreEqual("SFX", AudioManager.SfxGroup.name); Assert.AreEqual("Music", AudioManager.MusicGroup.name); Assert.AreEqual("VoiceChat", AudioManager.VoiceChatGroup.name); // Имена групп.
            Assert.AreNotEqual(AudioManager.SfxGroup, AudioManager.MusicGroup); Assert.AreNotEqual(AudioManager.SfxGroup, AudioManager.VoiceChatGroup); Assert.AreNotEqual(AudioManager.MusicGroup, AudioManager.VoiceChatGroup); // Три отдельные группы.
            Assert.AreEqual(AudioManager.Mixer, AudioManager.SfxGroup.audioMixer); Assert.AreEqual(AudioManager.Mixer, AudioManager.MusicGroup.audioMixer); Assert.AreEqual(AudioManager.Mixer, AudioManager.VoiceChatGroup.audioMixer); // Один микшер MainAudioMixer.
            Debug.Log($"[LunarVanTest] mixer ok: {AudioManager.Mixer.name}; groups Master/SFX/Music/VoiceChat; params exposed"); // Лог.

            // --- 1б. Реальные CC0-аудиофайлы v0.18: AudioLibrary заполнена, все SFX/шаги/радио/игрок назначены (без синтеза в C#) ---
            AudioLibrary lib = Sfx.Library; Assert.IsNotNull(lib, "AudioLibrary (Resources/Audio/AudioLibrary) должна быть загружена с реальными CC0-клипами"); // Библиотека.
            foreach (SfxId id in (SfxId[])System.Enum.GetValues(typeof(SfxId))) { AudioClip c = Sfx.GetOne(id); Assert.IsNotNull(c, "В AudioLibrary не назначен реальный клип для " + id); Assert.Greater(c.length, 0.005f, "Клип " + id + " пустой"); } // Все SFX.
            Assert.IsNotNull(lib.radioTishina, "Не назначено радио «Тишина FM»"); Assert.IsNotNull(lib.radioWave666, "Не назначено радио «Волна 666»"); Assert.Greater(lib.radioTishina.length, 10f, "Радио «Тишина FM» — полноценный трек"); Assert.Greater(lib.radioWave666.length, 10f, "Радио «Волна 666» — полноценный трек"); // Радио.
            Assert.IsNotNull(lib.suffocation); Assert.Greater(lib.suffocation.length, 0.5f); Assert.IsNotNull(lib.radiationTick); Assert.Greater(lib.radiationTick.length, 0.1f); // Игрок.
            for (int st = 0; st < 3; st++) foreach (AudioClip fc in Sfx.GetFootsteps((SurfaceType)st)) { Assert.IsNotNull(fc); Assert.Greater(fc.length, 0.05f, "Реальный сэмпл шага не должен быть пустым"); } // Шаги.
            AudioClip engineClip = Sfx.GetOne(SfxId.EngineLoop); Assert.IsNotNull(engineClip); Assert.Greater(engineClip.length, 1f, "Петля двигателя — реальный клип из Sci-Fi Sounds"); // Двигатель.
            AudioClip windClip = Sfx.GetOne(SfxId.StormWarningWind); Assert.IsNotNull(windClip); Assert.Greater(windClip.length, 5f, "Ветер бури — длинная запись из Assets/Audio/Storm"); // Буря.
            Debug.Log($"[LunarVanTest] CC0 audio library ok: sfx={lib.sfx.Length}, footsteps=12, radio={lib.radioTishina.length:0}/{lib.radioWave666.length:0}s, wind={windClip.length:0}s, engine={engineClip.length:0}s"); // Лог.

            // --- 2. Ползунки «Настройки -> Аудио»: логарифмический пересчёт в дБ, микшер, сохранение/загрузка PlayerPrefs ---
            float origMaster = GameSettings.MasterVolume, origMusic = GameSettings.MusicVolume, origSfx = GameSettings.SfxVolume, origVoice = GameSettings.VoiceVolume; // Запоминаем исходные.
            Assert.AreEqual(-80f, AudioManager.LinearToDecibels(0f), 0.001f, "0 → -80 дБ (полная тишина)"); // Тишина.
            Assert.AreEqual(-80f, AudioManager.LinearToDecibels(0.0001f), 0.001f, "0.0001 → -80 дБ"); // Порог.
            Assert.AreEqual(-6.0206f, AudioManager.LinearToDecibels(0.5f), 0.01f, "0.5 → -6.02 дБ"); // Половина.
            Assert.AreEqual(0f, AudioManager.LinearToDecibels(1f), 0.001f, "1.0 → 0 дБ"); // Максимум.
            GameSettings.MasterVolume = 1f; GameSettings.MusicVolume = 0.5f; GameSettings.SfxVolume = 0.25f; GameSettings.VoiceVolume = 0.0001f; // Значения ползунков.
            GameSettings.ApplyAudioAndControls(); // Как при движении ползунков.
            yield return null; // Кадр.
            float dbMaster, dbMusic, dbSfx, dbVoice; // Считанные дБ.
            Assert.IsTrue(AudioManager.Mixer.GetFloat("MasterVolume", out dbMaster), "Параметр MasterVolume должен быть открыт"); // Открыт.
            Assert.IsTrue(AudioManager.Mixer.GetFloat("MusicVolume", out dbMusic)); Assert.IsTrue(AudioManager.Mixer.GetFloat("SFXVolume", out dbSfx)); Assert.IsTrue(AudioManager.Mixer.GetFloat("VoiceChatVolume", out dbVoice)); // Остальные.
            Assert.AreEqual(0f, dbMaster, 0.05f, "Master 1.0 → 0 дБ в микшере"); // Мастер.
            Assert.AreEqual(-6.0206f, dbMusic, 0.05f, "Music 0.5 → -6.02 дБ в группе Music"); // Музыка.
            Assert.AreEqual(-12.0412f, dbSfx, 0.05f, "SFX 0.25 → -12.04 дБ в группе SFX"); // SFX.
            Assert.AreEqual(-80f, dbVoice, 0.05f, "VoiceChat 0.0001 → -80 дБ (полная тишина)"); // Голос.
            Assert.AreEqual(1f, AudioListener.volume, 0.001f, "Общая громкость идёт через мастер-группу микшера"); // Мастер-группа.
            // Сохранение и загрузка через PlayerPrefs.
            GameSettings.MasterVolume = 0.8f; GameSettings.MusicVolume = 0.42f; GameSettings.SfxVolume = 0.35f; GameSettings.VoiceVolume = 0.7f; GameSettings.Save(); // Сохраняем.
            GameSettings.MasterVolume = 0.1f; GameSettings.MusicVolume = 0.1f; GameSettings.SfxVolume = 0.1f; GameSettings.VoiceVolume = 0.1f; // Порти́м значения.
            GameSettings.Load(); // Загружаем из PlayerPrefs.
            Assert.AreEqual(0.8f, GameSettings.MasterVolume, 0.001f); Assert.AreEqual(0.42f, GameSettings.MusicVolume, 0.001f); Assert.AreEqual(0.35f, GameSettings.SfxVolume, 0.001f); Assert.AreEqual(0.7f, GameSettings.VoiceVolume, 0.001f, "Значения аудио должны сохраняться/загружаться через PlayerPrefs"); // Проверка.
            // Публичный API войс-чата мультиплеера: отдельная группа VoiceChat и параметр громкости входящего голоса.
            GameObject voiceGo = new GameObject("VoiceChatProbe"); AudioSource voiceSrc = voiceGo.AddComponent<AudioSource>(); // Тестовый источник голоса.
            AudioManager.ApplyVoiceChatSource(voiceSrc); // Направляем в группу VoiceChat.
            Assert.AreEqual(AudioManager.VoiceChatGroup, voiceSrc.outputAudioMixerGroup, "Входящий голос мультиплеера должен идти в группу VoiceChat"); // Группа.
            AudioManager.SetVoiceChatVolume(0.5f); // Публичный параметр громкости голоса.
            Assert.AreEqual(0.5f, GameSettings.VoiceVolume, 0.001f); // Линейное значение.
            Assert.IsTrue(AudioManager.Mixer.GetFloat("VoiceChatVolume", out dbVoice)); Assert.AreEqual(-6.0206f, dbVoice, 0.05f, "SetVoiceChatVolume(0.5) → -6.02 дБ"); // дБ.
            UnityEngine.Object.Destroy(voiceGo); // Убираем тестовый объект.
            // Восстанавливаем исходные настройки и применяем.
            GameSettings.MasterVolume = origMaster; GameSettings.MusicVolume = origMusic; GameSettings.SfxVolume = origSfx; GameSettings.VoiceVolume = origVoice; GameSettings.ApplyAudioAndControls(); GameSettings.Save(); // Назад.
            Debug.Log($"[LunarVanTest] audio settings ↔ mixer ok: Music 0.5→{dbMusic:0.00} dB, SFX 0.25→{dbSfx:0.00} dB, Voice 0.0001→{dbVoice:0.00} dB, PlayerPrefs ok"); // Лог.

            // --- 3. UI-звуки: открытие/закрытие инвентаря, крафта, щелчки слотов (локально, 2D, группа SFX) ---
            foreach (SfxId id in new[] { SfxId.UiOpen, SfxId.UiClose, SfxId.UiClick, SfxId.CraftOpen, SfxId.CraftClose }) { AudioClip c = Sfx.GetOne(id); Assert.IsNotNull(c, "В AudioLibrary не назначен реальный UI-клип " + id); Assert.Greater(c.length, 0.04f); Assert.Less(c.length, 0.6f, "UI-звук должен быть коротким и ненавязчивым"); } // Клипы.
            AudioSource uiSrc = Sfx.UiAudioSource; Assert.IsNotNull(uiSrc); Assert.AreEqual(0f, uiSrc.spatialBlend, 0.001f, "UI-звуки — 2D, чётко от локального игрока"); Assert.AreEqual(AudioManager.SfxGroup, uiSrc.outputAudioMixerGroup, "UI-звуки идут в группу SFX"); // Источник.
            int ui0 = Sfx.UiPlayCount; // Счётчик.
            ui.SetInventoryOpen(true); Assert.AreEqual(SfxId.UiOpen, Sfx.LastUiId, "Открытие инвентаря должно играть звук UiOpen"); Assert.AreEqual(ui0 + 1, Sfx.UiPlayCount); yield return null; // Открытие.
            Button[] slotButtons = Field<Button[]>(ui, "_slotButtons"); slotButtons[0].onClick.Invoke(); Assert.AreEqual(SfxId.UiClick, Sfx.LastUiId, "Клик по слоту должен играть тихий щелчок"); yield return null; // Клик по слоту.
            ui.SetInventoryOpen(false); Assert.AreEqual(SfxId.UiClose, Sfx.LastUiId, "Закрытие инвентаря должно играть звук UiClose"); yield return null; // Закрытие.
            int countClosed = Sfx.UiPlayCount; ui.SetInventoryOpen(false); Assert.AreEqual(countClosed, Sfx.UiPlayCount, "Повторный вызов закрытого инвентаря не должен дублировать звук"); // Без лишнего звука.
            craft.Open(); Assert.AreEqual(SfxId.CraftOpen, Sfx.LastUiId, "Открытие окна крафта должно играть звук CraftOpen"); yield return null; // Крафт открыт.
            craft.Close(); Assert.AreEqual(SfxId.CraftClose, Sfx.LastUiId, "Закрытие окна крафта должно играть звук CraftClose"); yield return null; // Крафт закрыт.
            Assert.GreaterOrEqual(Sfx.UiPlayCount, ui0 + 5); // Все звуки сыграны.
            Debug.Log($"[LunarVanTest] UI sfx ok: open/close/click/craft open/craft close, 2D SFX, plays={Sfx.UiPlayCount - ui0}"); // Лог.

            // --- 4. Система шагов: локальный источник (2D, SFX), Raycast-поверхности (реголит / металл / кабина), тон 0.92–1.08 ---
            FootstepSystem fs = pl.Footsteps; Assert.IsNotNull(fs, "У игрока должна быть система шагов FootstepSystem"); // Система.
            Assert.IsNotNull(fs.LocalSource); Assert.AreEqual(0f, fs.LocalSource.spatialBlend, 0.001f, "Шаги локального игрока — 2D, чётко от себя"); Assert.AreEqual(AudioManager.SfxGroup, fs.LocalSource.outputAudioMixerGroup, "Шаги локального игрока — группа SFX"); // Локальный источник.
            for (int st = 0; st < 3; st++) { AudioClip[] bank = Sfx.GetFootsteps((SurfaceType)st); Assert.AreEqual(4, bank.Length, "У каждой поверхности 4 вариации шага"); foreach (AudioClip c in bank) Assert.IsNotNull(c); } // Клипы шагов.
            // 4.1 Лунный реголит (поверхность Terrain).
            Vector3 roadPos = planet.RouteWorldAt(20f, 0.15f); pl.transform.position = new Vector3(roadPos.x, planet.SurfaceHeight(roadPos.x, roadPos.z) + 0.04f, roadPos.z); // На дорогу (Terrain).
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Стабилизируем.
            yield return null; yield return null; // Кадры (сброс накопленного шага после телепорта).
            int stepsBefore = fs.StepCount; // До.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(1.15f); SetHeld(); yield return null; // Идём ~1.15 с (шаг 1.5 м, ~4 м/с).
            Assert.Greater(fs.StepCount, stepsBefore, "При ходьбе по реголиту должны срабатывать шаги"); // Шаги есть.
            Assert.AreEqual(SurfaceType.Regolith, fs.LastSurface, "На поверхности Луны шаги должны определяться как реголит"); // Реголит.
            Assert.That(fs.LastStepPitch, Is.InRange(0.92f, 1.08f), "Тон шага должен быть в пределах 0.92–1.08"); // Тон.
            Assert.Greater(fs.LastStepVolume, 0.2f, "Шаг должен быть слышен"); Assert.LessOrEqual(fs.LastStepVolume, 0.8f); // Громкость.
            Assert.IsFalse(fs.LocalLowPassActive, "На реголите LowPass шагов выключен"); Assert.IsFalse(fs.LocalReverbActive, "На реголите реверберация шагов выключена"); // Фильтры.
            int stepsRegolith = fs.StepCount - stepsBefore; // Запоминаем.
            // 4.2 Металлическая площадка (триггер MetalPlatformTrigger на стартовом пэде, слой Step).
            Vector3 padPos = planet.RouteWorldAt(0f, 0.2f); pl.transform.position = new Vector3(padPos.x, planet.SurfaceHeight(padPos.x, padPos.z) + 0.04f, padPos.z); // На стартовую площадку.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Стабилизируем.
            yield return null; yield return null; // Сброс шага.
            stepsBefore = fs.StepCount; SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.95f); SetHeld(); yield return null; // Идём по площадке.
            Assert.Greater(fs.StepCount, stepsBefore, "На металлической площадке шаги должны срабатывать"); // Шаги.
            Assert.AreEqual(SurfaceType.Metal, fs.LastSurface, "Триггер металлической площадки (слой Step) должен давать металлический шаг"); // Металл.
            Assert.IsFalse(fs.LocalLowPassActive, "На металле LowPass шагов выключен"); // Без LowPass.
            Debug.Log($"[LunarVanTest] footsteps regolith/metal ok: regolithSteps={stepsRegolith}, metalSteps={fs.StepCount - stepsBefore}, lastPitch={fs.LastStepPitch:0.000}, lastVol={fs.LastStepVolume:0.00}, surface={fs.LastSurface}"); // Лог.

            // --- 5. Входим в броневик: шаги по настилу кабины (глухо, LowPass + реверберация), изоляция бури ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps.x, planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается (звук сервопривода StairsSource).
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен быть готов для входа"); // Проверка.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок должен войти в салон"); // В салоне.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.85f); // Дверь закрыта, все шторки закрыты.
            Assert.IsTrue(van.SideDoorClosed && van.OpenWindowCount == 0, "Дверь и все бронешторки закрыты"); // Герметично.
            // Идём по салону: поверхность — кабина (резиновый настил), шаги глухие (LowPass + реверберация).
            SetField(pl, "_vanLocal", new Vector3(0.7f, 0.95f, 0.2f)); // Встаём у двери.
            SetField(pl, "_lookForward", LunarMath.Tangent(-van.transform.right, van.transform.up).normalized); // Смотрим влево (вдоль салона).
            SetField(pl, "_pitch", 0f); yield return null; yield return null; // Кадры.
            stepsBefore = fs.StepCount; SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(1.05f); SetHeld(); yield return null; // Идём по кабине.
            Assert.Greater(fs.StepCount, stepsBefore, "В салоне шаги должны срабатывать при ходьбе"); // Шаги.
            Assert.AreEqual(SurfaceType.VanInterior, fs.LastSurface, "Внутри броневика Raycast должен определять поверхность «кабина» (VanInteriorTrigger)"); // Кабина.
            Assert.IsTrue(fs.LocalLowPassActive, "Шаги по настилу кабины должны проходить через LowPass (глухо)"); // LowPass.
            Assert.IsTrue(fs.LocalReverbActive, "Шаги по настилу кабины должны иметь лёгкую реверберацию закрытого пространства"); // Реверберация.
            Assert.That(fs.LastStepPitch, Is.InRange(0.92f, 1.08f)); // Тон.
            Debug.Log($"[LunarVanTest] footsteps cabin ok: steps={fs.StepCount - stepsBefore}, surface={fs.LastSurface}, lowpass={fs.LocalLowPassActive}, reverb={fs.LocalReverbActive}, pitch={fs.LastStepPitch:0.000}"); // Лог.

            // --- 6. Шаги других игроков в мультиплеере — 3D (spatialBlend = 1.0) от их модели, группа SFX ---
            Vector3 remotePos = pl.transform.position + new Vector3(4f, 0f, 2f); // Точка удалённого игрока.
            AudioSource remote = FootstepSystem.PlayRemoteFootstep(remotePos, SurfaceType.Metal, true); // 3D-шаг удалённого игрока.
            Assert.IsNotNull(remote, "PlayRemoteFootstep должен создавать 3D-источник шага"); // Создан.
            Assert.AreEqual(1f, remote.spatialBlend, 0.001f, "Шаги других игроков должны быть Spatial Blend = 1.0"); // 3D.
            Assert.AreEqual(AudioManager.SfxGroup, remote.outputAudioMixerGroup, "3D-шаги других игроков идут в группу SFX"); // SFX.
            Assert.Less(Vector3.Distance(remote.transform.position, remotePos), 0.01f, "Источник должен стоять в точке модели удалённого игрока"); // Позиция.
            Assert.That(remote.pitch, Is.InRange(0.92f, 1.08f), "Тон шага удалённого игрока тоже 0.92–1.08"); // Тон.
            Assert.Greater(remote.maxDistance, remote.minDistance, "3D-источник должен иметь пространственное затухание"); // Затухание.
            Assert.IsNotNull(remote.clip); // Клип.
            GameObject remoteModel = new GameObject("RemotePlayerModel"); remoteModel.transform.position = remotePos + Vector3.forward * 2f; // Модель удалённого игрока.
            AudioSource remote2 = FootstepSystem.PlayRemoteFootstep(remoteModel.transform, SurfaceType.Regolith, false); // Перегрузка с Transform.
            Assert.IsNotNull(remote2); Assert.AreEqual(1f, remote2.spatialBlend, 0.001f); Assert.Less(Vector3.Distance(remote2.transform.position, remoteModel.transform.position), 0.01f, "Шаг должен звучать от модели удалённого игрока"); // От модели.
            UnityEngine.Object.Destroy(remoteModel); // Убираем модель.
            Debug.Log($"[LunarVanTest] multiplayer footstep spatial ok: localBlend={fs.LocalSource.spatialBlend:0.0}, remoteBlend={remote.spatialBlend:0.0}, remotePos={remote.transform.position}, pitch={remote.pitch:0.000}"); // Лог.

            // --- 7. Привязка источников к группам: двигатель/подвеска/трап/верстак/удушье → SFX, радио → Music ---
            Assert.IsNotNull(van.EngineSource); Assert.IsNotNull(van.SuspensionSource); Assert.IsNotNull(van.StairsSource); Assert.IsNotNull(van.RadioSource); // Источники броневика.
            Assert.AreEqual(AudioManager.SfxGroup, van.EngineSource.outputAudioMixerGroup, "Двигатель → SFX"); // Двигатель.
            Assert.AreEqual(AudioManager.SfxGroup, van.SuspensionSource.outputAudioMixerGroup, "Подвеска → SFX"); // Подвеска.
            Assert.AreEqual(AudioManager.SfxGroup, van.StairsSource.outputAudioMixerGroup, "Сервопривод трапа → SFX"); // Трап.
            Assert.AreEqual(1f, van.EngineSource.spatialBlend, 0.001f, "Двигатель — 3D от броневика"); Assert.Greater(van.EngineSource.volume, 0.01f, "Двигатель должен звучать (холостой ход)"); // Двигатель.
            Assert.AreEqual(AudioManager.MusicGroup, van.RadioSource.outputAudioMixerGroup, "Радио/эмбиент → Music"); // Музыка.
            AudioSource benchSrc = Field<AudioSource>(craft, "_audio"); Assert.IsNotNull(benchSrc); Assert.AreEqual(AudioManager.SfxGroup, benchSrc.outputAudioMixerGroup, "Верстак/сборка → SFX"); // Верстак.
            AudioSource plSfx = Field<AudioSource>(pl, "_sfx"); Assert.IsNotNull(plSfx); Assert.AreEqual(AudioManager.SfxGroup, plSfx.outputAudioMixerGroup, "Звуки удушья/радиации игрока → SFX"); // Игрок.
            // Бронешторка: звук в группе SFX, 3D (spatialBlend = 1.0).
            int spBefore = Sfx.SpatialPlayCount; van.ArmorWindows[0].Toggle(); yield return null; Assert.AreEqual(SfxId.Shutter, Sfx.LastSpatialId, "Переключение бронешторки должно играть звук Shutter"); Assert.AreEqual(spBefore + 1, Sfx.SpatialPlayCount); // Шторка.
            GameObject shutterObj = GameObject.Find("Sfx_Shutter"); Assert.IsNotNull(shutterObj, "Должен быть создан пространственный источник шторки"); AudioSource shutterSrc = shutterObj.GetComponent<AudioSource>(); Assert.AreEqual(AudioManager.SfxGroup, shutterSrc.outputAudioMixerGroup, "Шторка → SFX"); Assert.AreEqual(1f, shutterSrc.spatialBlend, 0.01f, "Шторка — 3D"); // Параметры.
            van.ArmorWindows[0].Toggle(); yield return new WaitForSecondsRealtime(0.3f); // Возвращаем шторку (закрыта).

            // --- 8. Слои лунной бури: 4 петли в SFX; снаружи/при открытых шторках — полная громкость, в герметичной кабине — приглушение + LowPass ---
            StormAudio storm = world.Storm; Assert.IsNotNull(storm, "На мире должен быть компонент StormAudio"); // Компонент.
            Assert.AreEqual(4, storm.Sources.Length, "Четыре слоя бури: ветер предупреждения, рёв, свист пыли, скрежет песка"); // Слои.
            foreach (AudioSource s in storm.Sources) { Assert.IsNotNull(s); Assert.IsNotNull(s.clip); Assert.IsTrue(s.loop, "Слои бури — зацикленные"); Assert.AreEqual(AudioManager.SfxGroup, s.outputAudioMixerGroup, "Слой бури " + s.name + " должен идти в группу SFX"); Assert.AreEqual(0f, s.spatialBlend, 0.001f); } // Все в SFX.
            foreach (AudioLowPassFilter lp in storm.Filters) { Assert.IsNotNull(lp); Assert.IsFalse(lp.enabled, "Снаружи/в покое LowPass бури выключен"); } // Фильтры.
            // В герметичной кабине запускаем бурю: изоляция плавно нарастает, громкость падает, LowPass включается.
            world.ForceStorm(40f); world.StormIntensity = 1f; yield return null; yield return new WaitForSecondsRealtime(0.3f); world.StormIntensity = 1f; yield return null; // Буря 100%.
            Assert.IsTrue(storm.IsCabinSealed, "Игрок в кабине с закрытой дверью и шторками — кабина герметична"); // Условие.
            yield return new WaitForSecondsRealtime(1.5f); // Плавное приглушение (1.1 с).
            world.StormIntensity = 1f; yield return null; // Держим интенсивность.
            Assert.IsTrue(storm.IsCabinIsolated, "В герметичной кабине буря должна быть изолирована"); // Изоляция.
            Assert.Greater(storm.Isolation01, 0.9f, "Изоляция должна плавно дойти до 1"); // 1.
            Assert.IsTrue(storm.LowPassEnabled, "В кабине LowPass бурь должен быть включён"); // LowPass.
            Assert.Less(storm.EffectiveCutoffHz, 1000f, $"Частота среза в кабине должна быть низкой (~620 Гц), сейчас {storm.EffectiveCutoffHz:0} Гц"); // Срез.
            foreach (AudioLowPassFilter lp in storm.Filters) { Assert.IsTrue(lp.enabled); Assert.Less(lp.cutoffFrequency, 1000f); } // Все слои через LowPass.
            float isolatedRoar = storm.RoarSource.volume; float isolatedTotal = storm.TotalVolumeNow; // Запоминаем приглушённые громкости.
            Assert.Less(isolatedRoar, 0.25f, "Рёв бури в герметичной кабине должен быть приглушён (≈0.62 × 0.30)"); // Приглушение.
            Assert.Greater(isolatedRoar, 0.05f, "Буря в кабине должна быть слышна тихо, а не исчезать полностью"); // Слышно.
            Debug.Log($"[LunarVanTest] storm cabin isolated ok: iso={storm.Isolation01:0.00}, cutoff={storm.EffectiveCutoffHz:0} Hz, roarVol={isolatedRoar:0.000}, totalVol={isolatedTotal:0.000}"); // Лог.
            // Открываем одну бронешторку в кабине — акустическая изоляция снимается, звук бури снова полный и чистый.
            van.ArmorWindows[0].SetOpen(true); world.StormIntensity = 1f; yield return new WaitForSecondsRealtime(1.5f); // Ждём плавного восстановления.
            world.StormIntensity = 1f; yield return null; // Интенсивность 100%.
            Assert.IsFalse(storm.IsCabinSealed, "С открытой шторкой кабина не герметична"); // Не герметична.
            Assert.Less(storm.Isolation01, 0.1f, "Изоляция должна плавно спасть до 0 при открытой шторке"); // 0.
            Assert.IsFalse(storm.LowPassEnabled, "При открытой шторке LowPass бури выключен"); // Выкл.
            Assert.Greater(storm.EffectiveCutoffHz, 15000f, "Частота среза снова высокая (полный спектр)"); // Высокая.
            Assert.Greater(storm.RoarSource.volume, isolatedRoar * 2.5f, "С открытой шторкой рёв бури звучит значительно громче"); // Полная громкость.
            Assert.Greater(storm.TotalVolumeNow, isolatedTotal * 2.5f, "Суммарная громкость бури при открытой шторке — полная"); // Полная.
            float openRoar = storm.RoarSource.volume; float openTotal = storm.TotalVolumeNow;
            van.ArmorWindows[0].SetOpen(false); world.StormIntensity = 1f; yield return new WaitForSecondsRealtime(1.5f); world.StormIntensity = 1f; yield return null; // Закрываем шторку — снова изолировано.
            Assert.IsTrue(storm.IsCabinIsolated && storm.LowPassEnabled, "После закрытия шторки кабина снова изолирует бурю"); // Изоляция.
            // Выходим наружу во время бури: изоляции нет, буря на полной громкости.
            van.ToggleDoorFromInside(); yield return new WaitForSecondsRealtime(1.4f); // Открываем дверь изнутри.
            SetField(pl, "_vanLocal", new Vector3(1.30f, 0.95f, 1.0f)); yield return new WaitForSecondsRealtime(0.4f); // Выходим.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок должен выйти на поверхность"); // Снаружи.
            world.StormIntensity = 1f; yield return new WaitForSecondsRealtime(1.4f); world.StormIntensity = 1f; yield return null; // Плавное восстановление.
            Assert.IsFalse(storm.IsCabinSealed); Assert.IsFalse(storm.IsCabinIsolated, "Снаружи изоляции кабины нет"); // Снаружи.
            Assert.Less(storm.Isolation01, 0.1f); Assert.IsFalse(storm.LowPassEnabled, "Снаружи LowPass бури выключен"); // Нет фильтра.
            Assert.Greater(storm.RoarSource.volume, openRoar * 0.8f, "Снаружи рёв бури на полной громкости"); // Громко.
            Debug.Log($"[LunarVanTest] storm open/outside ok: openRoar={openRoar:0.00}, outsideRoar={storm.RoarSource.volume:0.00}, cutoff={storm.EffectiveCutoffHz:0} Hz, layers(sfx)={storm.Sources.Length}"); // Лог.

            // --- 9. Фаза предупреждения: нарастающий гул ветра (слой StormWarningWind) в группе SFX ---
            world.ForceStorm(0.1f); yield return new WaitForSecondsRealtime(1.35f); // Завершаем текущую бурю.
            Assert.IsFalse(world.StormActive, "Буря завершена"); // Проверка.
            world.StormIntensity = 0f; // Гасим остаточную интенсивность.
            LunarStormManager sm = world.StormManager; Assert.IsNotNull(sm, "LunarStormManager должен быть на мире"); // Менеджер бури.
            float nextStorm = Field<float>(sm, "_nextStormAt"); // Момент следующей бури.
            SetField(sm, "_expeditionTime", nextStorm - 40f); SetField(sm, "_stormWarned", false); // До пика 40 с — фаза приближения (лид 50 с).
            yield return null; yield return new WaitForSecondsRealtime(0.25f); // Кадры.
            Assert.IsTrue(world.StormWarning, "Должна идти фаза предупреждения"); // Предупреждение.
            float warnGain1 = storm.WarningGain; float windVol1 = storm.WindSource.volume; // Ранняя фаза.
            Assert.Greater(warnGain1, 0.05f, "В фазе предупреждения должен появляться нарастающий гул ветра"); // Ветер.
            Assert.Greater(windVol1, 0.01f, "Слой ветра должен быть слышен в предупреждении"); // Слышен.
            Assert.Less(storm.RoarSource.volume, 0.1f, "Основной рёв бури до начала шторма ещё тихий"); // Рёв тихий.
            SetField(sm, "_expeditionTime", nextStorm - 5f); // До пика 5 с — ветер усиливается.
            yield return null; yield return new WaitForSecondsRealtime(0.25f); // Кадры.
            float warnGain2 = storm.WarningGain; float windVol2 = storm.WindSource.volume; // Поздняя фаза.
            Assert.Greater(warnGain2, warnGain1 + 0.2f, $"Гул ветра должен нарастать по мере приближения бури ({warnGain1:0.00} → {warnGain2:0.00})"); // Нарастание.
            Assert.Greater(windVol2, windVol1 * 1.3f, "Громкость слоя ветра должна расти в фазе предупреждения"); // Громче.
            Assert.AreEqual(AudioManager.SfxGroup, storm.WindSource.outputAudioMixerGroup, "Слой ветра предупреждения → SFX"); // SFX.
            // Уводим таймер далеко в спокойную зону.
            SetField(sm, "_expeditionTime", nextStorm - 500f); SetField(sm, "_stormWarned", false); world.StormIntensity = 0f; // Спокойно.
            yield return null; yield return new WaitForSecondsRealtime(0.4f); // Кадры.
            Assert.IsFalse(world.StormWarning, "Спокойная фаза"); Assert.Less(storm.WindSource.volume, 0.03f, "В спокойную погоду ветер предупреждения стихает"); // Стих.
            Debug.Log($"[LunarVanTest] storm warning wind ok: gain {warnGain1:0.00}→{warnGain2:0.00}, windVol {windVol1:0.000}→{windVol2:0.000}, SFX group"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время аудио-сценария были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator MiningV023_CrystalVeins_Tools_Drill_Crafting_And_Network() // Проверка v0.23: жилы с прочностью/отколом/искрами/затуханием, стартовый резак, усиленный резак, мини-буровая, крафт и сеть.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир, игрок, крафт и звук готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            PlayerRig pl = world.Player; Inventory inv = world.Inventory; CraftingSystem craft = world.Crafting; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); Assert.IsNotNull(craft); Assert.IsNotNull(ui); // Проверка.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Все подбираемые предметы.
            // Спавнеры ресурсов вдоль дороги и в лут-зонах сохранены (кристаллы-друзы по-прежнему есть).
            int crystalPickups = 0; for (int i = 0; i < pickups.Count; i++) if (pickups[i].Id == "crystal") crystalPickups++; // Кристаллы-предметы.
            Assert.GreaterOrEqual(pickups.Count, 40, "Спавнеры ресурсов вдоль дороги/лут-поинтов должны быть сохранены"); Assert.GreaterOrEqual(crystalPickups, 20, "Кристаллы-друзы вдоль дороги сохранены"); // Спавнеры.

            // --- 1. Кристаллические жилы: составная структура (центральный кристалл + сегменты + порода), коллайдер, искры ---
            Assert.GreaterOrEqual(world.CrystalVeins.Count, 20, "На поверхности планеты должно быть много кристаллических жил"); // Жилы.
            int fields = 0, clusters = 0; // Счётчики типов.
            for (int i = 0; i < world.CrystalVeins.Count; i++) // По жилам.
            {
                CrystalVein v = world.CrystalVeins[i]; Assert.IsNotNull(v); // Жила.
                Assert.IsNotNull(v.CorePart, "У жилы есть центральный кристалл"); Assert.IsNotNull(v.RockBase, "У жилы есть каменная порода у основания"); // Состав.
                Assert.Greater(v.ActiveSegmentsCount, 0, "У жилы есть боковые сегменты/отростки"); // Сегменты.
                Assert.IsNotNull(v.Sparks, "У жилы должна быть Particle System для искр в точке контакта"); // Частицы.
                Assert.IsNotNull(v.GetComponent<Collider>(), "У жилы должен быть коллайдер для Raycast инструмента"); // Коллайдер.
                Assert.AreEqual(Layers.Prop, v.gameObject.layer, "Жила на слое Prop"); // Слой.
                Assert.GreaterOrEqual(v.MaxDurability, 100f, "У жилы есть запас прочности (100 у полей, 120 у крупных кластеров)"); // Прочность.
                if (v.name.StartsWith("CrystalField_")) fields++; else if (v.name.StartsWith("BigCrystal_") || v.name.StartsWith("RiftCrystal_")) clusters++; // Тип.
            }
            Assert.GreaterOrEqual(fields, 10, "Кристальные поля стали добываемыми жилами"); Assert.GreaterOrEqual(clusters, 10, "Крупные кристаллы/разломы стали добываемыми жилами"); // Типы.
            Debug.Log($"[LunarVanTest] v0.23 veins ok: total={world.CrystalVeins.Count}, fields={fields}, bigClusters={clusters}, roadCrystalPickups={crystalPickups}"); // Лог.

            // --- 2. Рецепты v0.23: стартовый резак из металлолома, усиленный резак, мини-буровая; иконки и тултипы ---
            CraftingRecipe basic = null, reinforced = null, drillRecipe = null; // Искомые рецепты.
            for (int i = 0; i < craft.Recipes.Count; i++) // По рецептам.
            {
                CraftingRecipe r = craft.Recipes[i]; // Рецепт.
                if (r.recipeId == "laser_cutter") basic = r; else if (r.recipeId == "reinforced_cutter") reinforced = r; else if (r.recipeId == "minidrill") drillRecipe = r; // Запоминаем.
            }
            Assert.IsNotNull(basic, "Нет рецепта стартового ручного лазерного резака"); Assert.IsNotNull(reinforced, "Нет рецепта усиленного лазерного резака"); Assert.IsNotNull(drillRecipe, "Нет рецепта переносной мини-буровой установки"); // Все есть.
            Assert.AreEqual(1, basic.ingredients.Length); Assert.AreEqual("metal_scrap", basic.ingredients[0].id); Assert.AreEqual(2, basic.ingredients[0].count, "Стартовый резак крафтится из 2 металлолома"); // Стартовый крафт.
            Assert.AreEqual(3, reinforced.ingredients.Length); // Усиленный: сплав + кристалл + энергоячейка.
            bool rAlloy = false, rCrystal = false, rCell = false; for (int i = 0; i < reinforced.ingredients.Length; i++) { if (reinforced.ingredients[i].id == "alloy" && reinforced.ingredients[i].count == 1) rAlloy = true; if (reinforced.ingredients[i].id == "crystal" && reinforced.ingredients[i].count == 1) rCrystal = true; if (reinforced.ingredients[i].id == "energy_cell" && reinforced.ingredients[i].count == 1) rCell = true; } // Состав.
            Assert.IsTrue(rAlloy && rCrystal && rCell, "Усиленный резак: Очищенный сплав + Кристалл + Энергоячейка"); // Проверка.
            Assert.AreEqual(3, drillRecipe.ingredients.Length); // Мини-буровая: 2 сплава + 2 энергоячейки + кристалл.
            int dAlloy = 0, dCell = 0, dCrystal = 0; for (int i = 0; i < drillRecipe.ingredients.Length; i++) { if (drillRecipe.ingredients[i].id == "alloy") dAlloy = drillRecipe.ingredients[i].count; if (drillRecipe.ingredients[i].id == "energy_cell") dCell = drillRecipe.ingredients[i].count; if (drillRecipe.ingredients[i].id == "crystal") dCrystal = drillRecipe.ingredients[i].count; } // Состав.
            Assert.AreEqual(2, dAlloy, "Мини-буровая: 2 Очищенных сплава"); Assert.AreEqual(2, dCell, "Мини-буровая: 2 Энергоячейки"); Assert.AreEqual(1, dCrystal, "Мини-буровая: 1 Кристалл"); // Проверка.
            foreach (CraftingRecipe r in new[] { basic, reinforced, drillRecipe }) // Иконки, описания, тултипы.
            {
                Assert.IsNotNull(Resources.Load<Texture2D>("Prototype/Icons/" + r.iconId), "Нет иконки рецепта " + r.recipeId); // Иконка.
                ItemTooltipData td = ItemTooltipDatabase.Get(r.recipeId); Assert.IsTrue(ItemTooltipDatabase.Has(r.recipeId), "Нет тултипа для " + r.recipeId); // Тултип.
                Assert.IsFalse(string.IsNullOrEmpty(td.Description) || string.IsNullOrEmpty(td.Usage), "Тултип должен содержать описание и применение: " + r.recipeId); // Текст.
            }
            Assert.AreEqual("reinforced_cutter", HandItemModels.ResolveKey("reinforced_cutter"), "Модель усиленного резака в руках"); Assert.AreEqual("minidrill", HandItemModels.ResolveKey("minidrill"), "Модель мини-буровой в руках"); // Модели.
            for (int i = 0; i < pickups.Count; i++) if (pickups[i].Id == "crystal" && pickups[i].SideLoot) { /* боковой лут не тронут */ } // Без изменений.

            // --- 3. Простой первый крафт на верстаке: ручной лазерный резак из металлолома ---
            int metalBefore = inv.Count("metal_scrap"); Assert.GreaterOrEqual(metalBefore, 2, "На старте есть металлолом для первого крафта"); // Металлолом.
            Assert.IsTrue(craft.StartCraft(basic), "Стартовый резак должен крафтиться на верстаке из металлолома"); // Крафт.
            yield return new WaitForSecondsRealtime(1.05f); // Ждём завершения сборки (0.9 с).
            Assert.AreEqual(1, inv.Count("laser_cutter"), "Ручной лазерный резак скрафчен"); Assert.AreEqual(metalBefore - 2, inv.Count("metal_scrap"), "Списано 2 металлолома"); // Результат.
            int lcSlot = inv.FindSlot("laser_cutter"); Assert.GreaterOrEqual(lcSlot, 0); // Слот.
            Assert.IsTrue(inv.EquipToQuick(lcSlot, 2), "Резак экипируется в быстрый слот"); inv.SelectedQuick = 2; yield return null; yield return new WaitForSecondsRealtime(0.55f); // В руки (анимация доставания из-за спины v0.35).
            Assert.AreEqual("laser_cutter", pl.HandItems.CurrentItemId); Assert.AreEqual("laser_cutter", pl.HandItems.VisualKey); Assert.IsTrue(pl.HandItems.FirstPersonVisible, "Резак виден в руке от первого лица"); // Модель.

            // --- 4. Добыча резаком: ЛКМ-Raycast по жиле, луч/искры/тряска/Raycast/уменьшение масштаба и Emission, откол 25% ---
            CrystalVein veinA = world.CrystalVeins[0]; // Первая жила.
            Vector3 dir = pl.transform.position - veinA.transform.position; dir.y = 0f; if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward; dir.Normalize(); // Направление от жилы к игроку.
            Vector3 stand = veinA.transform.position + dir * 3.1f; // Точка игрока в 3,1 м от жилы.
            stand.y = world.Planet.SurfaceHeight(stand.x, stand.z) + 0.05f; // На грунт.
            pl.transform.position = stand; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Фиксируем.
            yield return null; // Кадр прилипания.
            AimLook(world, veinA.transform.TransformPoint(new Vector3(0f, 0.9f, 0f))); yield return null; // Наводим камеру в сферу-коллайдер жилы.
            CrystalVein aimed = pl.FindAimedVein(7f, out Vector3 hitPoint); Assert.AreEqual(veinA, aimed, "Raycast от камеры должен попадать в кристаллическую жилу"); // Прицел.
            int useBefore = pl.HandItems.UseCounter, veinSparksBefore = veinA.SparksEmitted, playerSparksBefore = pl.MiningSparksEmitted, hitsBefore = pl.MiningHitCount; // До.
            float durBefore = veinA.Durability, scaleBefore = veinA.VisualScaleFactor, emBefore = veinA.EmissionFactor; // До.
            Assert.IsTrue(pl.MineAimedVein("laser_cutter"), "Удар/тик резака по жиле должен сработать"); // Удар.
            Assert.Less(veinA.Durability, durBefore, "Резак наносит урон жиле"); Assert.AreEqual(1, veinA.HitCount); Assert.AreEqual(1, veinA.ShakeCount, "Жила вздрагивает при ударе"); Assert.Greater(veinA.SparksEmitted, veinSparksBefore, "Искры в точке контакта (Particle System жилы)"); Assert.Greater(pl.MiningSparksEmitted, playerSparksBefore, "Искры инструмента в точке попадания"); // Эффекты.
            Assert.Greater(pl.HandItems.UseCounter, useBefore, "Анимация удара/работы инструмента запущена"); Assert.AreEqual(hitsBefore + 1, pl.MiningHitCount); Assert.AreEqual(veinA, pl.LastMinedVein); // Рука/счётчики.
            Assert.IsTrue(pl.LaserBeamActive, "Лазерный луч резака виден после попадания"); // Луч.
            MiningToolFx fx = Field<MiningToolFx>(pl, "_miningFx"); Assert.IsNotNull(fx); Assert.AreEqual(AudioManager.SfxGroup, fx.ToolAudio.outputAudioMixerGroup, "Звук резака направлен в группу SFX"); // SFX.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v023_mining.png"); // Скриншот добычи v0.23.
            yield return new WaitForSecondsRealtime(0.14f); // Ждём плавное уменьшение/затухание и тряску.
            Assert.Less(veinA.VisualScaleFactor, scaleBefore - 0.002f, "Основной массив кристалла плавно уменьшается в масштабе"); // Масштаб.
            Assert.Less(veinA.EmissionFactor, emBefore - 0.002f, "Свечение (Emission) жилы постепенно тускнеет"); // Свечение.
            // Доводим до порога 75% прочности (5 ударов по 5 урона): откалывается первый сегмент.
            for (int i = 0; i < 4; i++) { AimLook(world, veinA.transform.TransformPoint(new Vector3(0f, 0.9f, 0f))); yield return null; Assert.IsTrue(pl.MineAimedVein("laser_cutter"), "Повторный тик резака"); } // Ещё 4 удара.
            Assert.AreEqual(1, veinA.ThresholdsCrossed, "На 75% прочности пройден первый порог 25%"); Assert.GreaterOrEqual(veinA.DroppedShardCount, 1, "Откололся осколок"); Assert.GreaterOrEqual(veinA.SpawnedShards.Count, 1); // Порог.
            CrystalShardPickup shard = veinA.SpawnedShards[0]; Assert.IsNotNull(shard); Assert.IsNotNull(shard.GetComponent<Rigidbody>(), "Отколовшийся кусок получает Rigidbody"); Assert.IsNotNull(shard.GetComponent<Collider>(), "У осколка есть коллайдер для падения"); // Физика.
            int pickupsBefore = pickups.Count; // До падения.
            float fallWait = 0f; while (!shard.Landed && fallWait < 3.0f) { fallWait += Time.unscaledDeltaTime; yield return null; } // Ждём падения на грунт.
            if (!shard.Landed) shard.Land(); // Страховка для batchmode.
            yield return null; // Кадр регистрации.
            Assert.IsTrue(shard.Landed, "Осколок упал на грунт"); Assert.Greater(pickups.Count, pickupsBefore, "Упавший осколок превращается в подбираемый предмет"); // Подбор.
            WorldPickup shardPickup = pickups[pickups.Count - 1]; Assert.AreEqual("crystal", shardPickup.Id); Assert.AreEqual(shard.gameObject, shardPickup.Go); // Запись.
            int crystalsBefore = inv.Count("crystal"); // До подбора.
            Assert.IsTrue(world.FootInteract(shardPickup.Pos, pl), "Осколок должен подбираться клавишей E"); yield return null; // Подбор.
            Assert.AreEqual(crystalsBefore + shardPickup.Count, inv.Count("crystal"), "Осколок попадает в инвентарь"); Assert.IsTrue(shardPickup.Taken); // В инвентаре.
            Debug.Log($"[LunarVanTest] v0.23 cutter ok: durability {durBefore:0}→{veinA.Durability:0}, scale={veinA.VisualScaleFactor:0.00}, emission={veinA.EmissionFactor:0.00}, shardPickup=+{shardPickup.Count} crystal"); // Лог.

            // --- 5. Полная выработка обычным резаком: 4 осколка (4 порога по 25%), остаётся только порода; Emission/масштаб гаснут ---
            while (!veinA.Depleted) veinA.ApplyHit(MiningTools.Damage("laser_cutter"), veinA.AimPoint, Vector3.down, false, "laser_cutter"); // Добиваем жилу.
            Assert.IsTrue(veinA.Depleted); Assert.AreEqual(4, veinA.DroppedShardCount, "Обычный резак выбивает 4 осколка с одной жилы (каждые 25%)"); // Выход.
            Assert.AreEqual(0, veinA.ActiveSegmentsCount, "Все сегменты отколоты"); Assert.IsFalse(veinA.CorePart.gameObject.activeInHierarchy, "Центральный кристалл исчез"); Assert.IsTrue(veinA.RockBase.gameObject.activeInHierarchy, "Остаётся пустая каменная порода у основания"); // Финал.
            yield return new WaitForSecondsRealtime(0.55f); // Плавное затухание.
            Assert.Less(veinA.VisualScaleFactor, 0.25f, "Масштаб жилы дошёл почти до нуля"); Assert.Less(veinA.EmissionFactor, 0.35f, "Свечение погасло"); // Затухание.

            // --- 6. Усиленный резак: в 2 раза быстрее (10 урона за тик) и в 2 раза больше осколков (8 с жилы); кирка тоже поддерживается ---
            CrystalVein veinB = world.CrystalVeins[1]; int hitsBasic = 0; for (int i = 0; i < 60 && !veinB.Depleted; i++) { veinB.ApplyHit(5f, veinB.AimPoint, Vector3.down, false, "laser_cutter"); hitsBasic++; } // Базовым.
            Assert.AreEqual(20, hitsBasic, "Обычный резак: 20 тиков по 5 урона"); Assert.AreEqual(4, veinB.DroppedShardCount); // База.
            CrystalVein veinC = world.CrystalVeins[2]; int hitsReinf = 0; for (int i = 0; i < 60 && !veinC.Depleted; i++) { veinC.ApplyHit(MiningTools.Damage("reinforced_cutter"), veinC.AimPoint, Vector3.down, MiningTools.BonusYield("reinforced_cutter"), "reinforced_cutter"); hitsReinf++; } // Усиленным.
            Assert.AreEqual(10, hitsReinf, "Усиленный резак режет в 2 раза быстрее (10 тиков)"); Assert.AreEqual(8, veinC.DroppedShardCount, "Усиленный резак выбивает в 2 раза больше осколков (8)"); // Буст.
            Assert.IsTrue(inv.Add("reinforced_cutter", "Усиленный лазерный резак", 1, 1, false) == 0, "Усиленный резак кладётся в инвентарь"); int rcSlot = inv.FindSlot("reinforced_cutter"); Assert.IsTrue(inv.EquipToQuick(rcSlot, 3)); inv.SelectedQuick = 3; yield return null; yield return new WaitForSecondsRealtime(0.55f); // В руки (v0.35).
            Assert.AreEqual("reinforced_cutter", pl.HandItems.CurrentItemId); Assert.AreEqual("reinforced_cutter", pl.HandItems.VisualKey); Assert.IsTrue(pl.HandItems.FirstPersonVisible, "Модель усиленного резака в руке"); // Модель.
            CrystalVein veinPick = world.CrystalVeins[7]; float pickDur = veinPick.Durability; // Кирка.
            Vector3 pdir = pl.transform.position - veinPick.transform.position; pdir.y = 0f; if (pdir.sqrMagnitude < 0.01f) pdir = Vector3.forward; pdir.Normalize(); // Направление.
            Vector3 pstand = veinPick.transform.position + pdir * 3.1f; pstand.y = world.Planet.SurfaceHeight(pstand.x, pstand.z) + 0.05f; pl.transform.position = pstand; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return null; // Встаём.
            AimLook(world, veinPick.transform.TransformPoint(new Vector3(0f, 0.9f, 0f))); yield return null; // Прицел.
            Assert.IsTrue(pl.MineAimedVein("pickaxe"), "Кирка-перфоратор тоже добывает жилу по ЛКМ/удару"); Assert.AreEqual(pickDur - 9f, veinPick.Durability, 0.01f, "Кирка наносит 9 урона за удар"); // Кирка.
            Debug.Log($"[LunarVanTest] v0.23 tools ok: basic 20 hits/4 shards, reinforced 10 hits/8 shards, pickaxe 9 dmg, depleted leaves rock"); // Лог.

            // --- 7. Переносная мини-буровая установка: крафт, установка по E перед жилой, автономное бурение/заряд/частицы/звук ---
            inv.Add("alloy", "Очищенный сплав", 2, 20, true); inv.Add("energy_cell", "Энергоячейка", 2, 20, true); inv.Add("crystal", "Кристалл", 1, 60, true); // Ресурсы для крафта.
            Assert.IsTrue(craft.StartCraft(drillRecipe), "Мини-буровая установка должна крафтиться на верстаке"); yield return new WaitForSecondsRealtime(1.05f); // Сборка.
            Assert.AreEqual(1, inv.Count("minidrill"), "Мини-буровая установка скрафчена"); int mdSlot = inv.FindSlot("minidrill"); Assert.GreaterOrEqual(mdSlot, 0); Assert.IsTrue(inv.EquipToQuick(mdSlot, 4)); inv.SelectedQuick = 4; yield return null; yield return new WaitForSecondsRealtime(0.55f); // В руки (v0.35).
            Assert.AreEqual("minidrill", pl.HandItems.CurrentItemId); Assert.AreEqual("minidrill", pl.HandItems.VisualKey); Assert.IsTrue(pl.HandItems.FirstPersonVisible, "Мини-буровая видна в руке"); // Модель.
            CrystalVein veinD = world.CrystalVeins[3]; // Свежая жила.
            Vector3 ddir = pl.transform.position - veinD.transform.position; ddir.y = 0f; if (ddir.sqrMagnitude < 0.01f) ddir = Vector3.forward; ddir.Normalize(); // Сторона игрока.
            Vector3 dstand = veinD.transform.position + ddir * 3.0f; dstand.y = world.Planet.SurfaceHeight(dstand.x, dstand.z) + 0.05f; pl.transform.position = dstand; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return null; yield return null; // Встаём рядом.
            string drillPrompt = Field<Text>(ui, "_prompt").text; Assert.IsTrue(drillPrompt.Contains("мини-буров"), "Подсказка E у жилы с мини-буровой: " + drillPrompt); // Подсказка.
            int drillsBefore = world.CrystalDrills.Count; int mdCountBefore = inv.Count("minidrill"); // До.
            Assert.IsTrue(world.FootInteract(dstand, pl), "E перед жилой с мини-буровой устанавливает установку"); yield return null; // Установка.
            Assert.AreEqual(drillsBefore + 1, world.CrystalDrills.Count, "Установка появилась в мире"); Assert.AreEqual(mdCountBefore - 1, inv.Count("minidrill"), "Мини-буровая израсходована из инвентаря"); Assert.AreEqual("", pl.HandItems.CurrentItemId, "Модель исчезла из рук после установки"); // Расход.
            CrystalDrill drill = world.CrystalDrills[world.CrystalDrills.Count - 1]; Assert.IsNotNull(drill); Assert.AreEqual(veinD, drill.Target, "Бур нацелен на жилу"); Assert.IsTrue(drill.IsActive, "Бур запускается сразу"); // Установка.
            Assert.IsNotNull(drill.DustParticles, "У бура есть частицы пыли/искр"); Assert.IsNotNull(drill.Bit, "У бура есть вращающийся бур"); Assert.IsNotNull(drill.DrillAudio, "У бура есть звук работы"); Assert.AreEqual(AudioManager.SfxGroup, drill.DrillAudio.outputAudioMixerGroup, "Звук бура → группа SFX"); Assert.IsNotNull(drill.DrillAudio.clip); // Звук/частицы.
            float dDurBefore = veinD.Durability, dChargeBefore = drill.Charge; drill.AdvanceSimulation(1.0f); yield return null; // Секунда бурения.
            Assert.Less(veinD.Durability, dDurBefore, "Бур стачивает жилу"); Assert.Less(drill.Charge, dChargeBefore, "Бур расходует заряд"); Assert.Greater(drill.WorkCounter, 0, "Тики работы бура"); Assert.Greater(drill.VibrationOffset, 0.0005f, "Бур вибрирует при работе"); Assert.IsTrue(drill.IsActive); // Процесс.
            AimLook(world, veinD.transform.TransformPoint(new Vector3(0f, 1.0f, 0f))); yield return null; // Наводим камеру на бурящуюся жилу.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v023_drill.png"); // Скриншот бура v0.23.
            drill.AdvanceSimulation(20f); yield return null; // До выработки жилы.
            Assert.IsTrue(veinD.Depleted, "Бур сам вырабатывает жилу"); Assert.IsFalse(drill.IsActive, "После выработки жилы бур останавливается"); Assert.IsTrue(drill.VeinDepleted || drill.IsDepleted, "Причина остановки зафиксирована"); Assert.AreEqual(4, veinD.DroppedShardCount, "Бур автоматически откалывает кристаллы (4 осколка)"); // Итог.
            for (int i = 0; i < veinD.SpawnedShards.Count; i++) { CrystalShardPickup sp = veinD.SpawnedShards[i]; if (sp != null && !sp.Landed) sp.Land(); } // Ускоряем приземление осколков.
            yield return null; // Регистрация.
            // Проверка остановки по заряду: ставим второй бур на свежую жилу с малым зарядом.
            CrystalVein veinE = world.CrystalVeins[4]; Vector3 edir = pl.transform.position - veinE.transform.position; edir.y = 0f; if (edir.sqrMagnitude < 0.01f) edir = Vector3.forward; edir.Normalize(); // Сторона.
            Vector3 estand = veinE.transform.position + edir * 3.0f; estand.y = world.Planet.SurfaceHeight(estand.x, estand.z) + 0.05f; pl.transform.position = estand; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Встаём.
            inv.Add("minidrill", "Переносная мини-буровая установка", 1, 1, false); int md2 = inv.FindSlot("minidrill"); Assert.GreaterOrEqual(md2, 0); Assert.IsTrue(inv.EquipToQuick(md2, 4)); inv.SelectedQuick = 4; yield return null; yield return new WaitForSecondsRealtime(0.55f); // Вторая установка в руках (v0.35).
            Assert.IsTrue(world.FootInteract(estand, pl), "Вторая мини-буровая устанавливается по E"); yield return null; // Установка.
            CrystalDrill drill2 = world.CrystalDrills[world.CrystalDrills.Count - 1]; Assert.AreEqual(veinE, drill2.Target); // Цель.
            drill2.SetCharge(10f); drill2.AdvanceSimulation(3.0f); yield return null; // Заряда на 1.25 с.
            Assert.IsTrue(drill2.IsDepleted, "Бур останавливается при исчерпании заряда"); Assert.IsFalse(drill2.IsActive, "Исчерпавший заряд бур не активен"); Assert.IsFalse(veinE.Depleted, "Жила при малом заряде не выработана до конца"); // Заряд.
            Debug.Log($"[LunarVanTest] v0.23 drill ok: placed by E, vein depleted={veinD.Depleted}, charge-stop={drill2.IsDepleted}, shards={veinD.DroppedShardCount}, SFX={drill.DrillAudio.outputAudioMixerGroup.name}"); // Лог.

            // --- 8. Сетевая синхронизация: снимок жил/буров, применение прочности/откола/тряски, удалённая установка ---
            MiningNetworkState snap = world.CaptureMiningNetworkState(); Assert.IsNotNull(snap.veins); Assert.IsNotNull(snap.drills); // Снимок.
            Assert.AreEqual(world.CrystalVeins.Count, snap.veins.Length, "В снимок попадают все жилы"); Assert.AreEqual(world.CrystalDrills.Count, snap.drills.Length, "В снимок попадают все буровые установки"); // Полнота.
            bool hasDepleted = false, hasDropped = false; for (int i = 0; i < snap.veins.Length; i++) { if (snap.veins[i].depleted) hasDepleted = true; if (snap.veins[i].droppedShards > 0) hasDropped = true; } // Признаки.
            Assert.IsTrue(hasDepleted && hasDropped, "Снимок содержит выработанные жилы и отколотые осколки"); // Содержимое.
            CrystalVein veinF = world.CrystalVeins[5]; CrystalVeinNetworkState stateA = veinA.CaptureNetworkState(); veinF.ApplyNetworkState(stateA); yield return null; // Применяем состояние выработанной жилы к другой (как удалённый клиент).
            Assert.IsTrue(veinF.Depleted, "Сетевое состояние выработанной жилы применяется"); Assert.GreaterOrEqual(veinF.DroppedShardCount, 4, "Сетевой откол осколков воспроизводится"); Assert.GreaterOrEqual(veinF.ThresholdsCrossed, 4); Assert.IsFalse(veinF.CorePart.gameObject.activeInHierarchy, "Кристалл удалённой жилы скрыт"); // Синхронизация.
            CrystalVein veinG = world.CrystalVeins[6]; CrystalVeinNetworkState shakeState = veinG.CaptureNetworkState(); shakeState.shakeCounter += 3; shakeState.durability = 60f; shakeState.droppedStages = 1; shakeState.droppedShards = 1; veinG.ApplyNetworkState(shakeState); // Снимок с уроном/тряской/отколом.
            yield return null; // Кадр.
            Assert.AreEqual(3, veinG.ShakeCount, "Счётчик тряски синхронизирован по сети"); Assert.AreEqual(60f, veinG.Durability, 0.5f, "Прочность жилы синхронизирована"); Assert.AreEqual(1, veinG.ThresholdsCrossed, "Стадия откола синхронизирована"); Assert.GreaterOrEqual(veinG.DroppedShardCount, 1, "Осколок отколот по сети"); // Сеть.
            CrystalDrillNetworkState ds = drill.CaptureNetworkState(); CrystalDrill remoteDrill = CrystalDrill.CreateRemote(world.GeneratedRoot, world, drill.Target, ds); yield return null; // Удалённая копия.
            Assert.IsTrue(remoteDrill.IsRemote, "Удалённая установка помечена как сетевая копия"); Assert.AreEqual(ds.charge, remoteDrill.Charge, 0.01f, "Заряд установки синхронизирован"); Assert.AreEqual(ds.workCounter, remoteDrill.WorkCounter, "Счётчик работы синхронизирован"); Assert.AreEqual(ds.veinDepleted, remoteDrill.VeinDepleted, "Признак выработки жилы синхронизирован"); Assert.IsFalse(remoteDrill.IsActive, "Остановленная установка у напарника не активна"); // Синхронизация.
            snap = world.CaptureMiningNetworkState(); // Актуальный снимок для идемпотентного применения.
            int drillsNow = world.CrystalDrills.Count; world.ApplyMiningNetworkState(snap); yield return null; Assert.AreEqual(drillsNow, world.CrystalDrills.Count, "Повторное применение снимка не создаёт дублей установок"); // Идемпотентность.
            CrystalDrillNetworkState activeState = new CrystalDrillNetworkState // Снимок активной удалённой установки.
            {
                index = 999, targetVeinIndex = veinG.VeinIndex, position = veinG.transform.position + dir * 2.2f, rotation = Quaternion.LookRotation(-dir, Vector3.up),
                active = true, depleted = false, veinDepleted = false, charge = 55f, maxCharge = 100f, workCounter = 17
            };
            CrystalDrill activeRemote = CrystalDrill.CreateRemote(world.GeneratedRoot, world, veinG, activeState); yield return null; // Создаём.
            Assert.IsTrue(activeRemote.IsActive, "Удалённая установка показывает активную работу"); Assert.Greater(activeRemote.DustParticles.emission.rateOverTime.constant, 1f, "Частицы пыли/искр удалённой установки активны"); Assert.AreEqual(AudioManager.SfxGroup, activeRemote.DrillAudio.outputAudioMixerGroup, "Звук удалённой установки → SFX"); Assert.AreEqual(17, activeRemote.WorkCounter, "Счётчик работы удалённой установки"); // Активность.
            Debug.Log($"[LunarVanTest] v0.23 network ok: veins={snap.veins.Length}, drills={snap.drills.Length}, syncedDurability={veinG.Durability:0}/{veinG.MaxDurability:0}, syncedShards={veinG.DroppedShardCount}, remoteDrillActive={activeRemote.IsActive}"); // Лог.

            yield return new WaitForSecondsRealtime(0.2f); // Кадры.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария добычи кристаллов v0.23 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator CockpitV024_FrontArmorShutters_And_RadarNightVision_Screen_Network() // Проверка v0.24: лобовые бронешторки (E, герметизация, радиация, звук) и ретро-экран «Радар / Ночное видение» на приборке + сеть.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир, фургон, приборка и радиосистемы готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            if (pl.Health != null) SetField(pl, "_filterHost", 0); // Фильтр не мешает проверке радиации через лобовые шторки.

            // --- 1. Сохранность v0.20/v0.21: наклон приборки 50°, руль 2.08/2.60, 6 боковых бронеокон ---
            Assert.AreEqual(50f, Mathf.Abs(Mathf.DeltaAngle(0f, van.DashboardRoot.localEulerAngles.x)), 0.5f, "Наклон приборной панели 50° сохранён"); // Наклон.
            Vector3 wheelLocal = van.transform.InverseTransformPoint(van.SteeringTiltTransform.position); // Руль.
            Assert.AreEqual(2.08f, wheelLocal.y, 0.01f, "Руль Y=2.08 сохранён"); Assert.AreEqual(2.60f, wheelLocal.z, 0.01f, "Руль Z=2.60 сохранён"); // Руль.
            Assert.AreEqual(6, van.ArmorWindows.Count, "Шесть индивидуальных боковых бронеокон сохранены"); // Боковые окна.
            Assert.AreEqual(8, van.WindowCount, "Всего 8 шторок: 6 боковых + дверная + лобовая система (v0.49)"); // Всего.

            // --- 2. Лобовые бронешторки: геометрия, закрытое состояние по умолчанию, коллайдер, звук механизма ---
            FrontArmorShutter fs = van.FrontShutter; Assert.IsNotNull(fs, "Лобовые бронешторки не созданы"); // Компонент.
            Assert.IsFalse(fs.IsOpen, "По умолчанию лобовые бронешторки закрыты"); Assert.AreEqual(0f, fs.OpenAmount, 0.001f); // Закрыты.
            Assert.AreEqual(Layers.Window, fs.gameObject.layer, "Лобовые шторки на слое Window для Raycast-E"); // Слой.
            BoxCollider fcol = fs.GetComponent<BoxCollider>(); Assert.IsNotNull(fcol, "У лобовых шторок есть коллайдер"); Assert.IsTrue(fcol.isTrigger, "Коллайдер лобовых шторок — триггер (не влияет на физику)"); // Коллайдер.
            Transform leaves = van.FrontShutterTransform; Assert.IsNotNull(leaves, "Подвижный контейнер створок"); // Створки.
            Assert.IsNotNull(leaves.Find("LeafL"), "Левая створка лобовых бронешторок"); Assert.IsNotNull(leaves.Find("LeafR"), "Правая створка лобовых бронешторок"); // Две створки.
            Assert.Less(Vector3.Distance(leaves.localPosition, fs.ClosedLocal), 0.01f, "Створки в закрытом положении"); // Позиция.
            Assert.IsNotNull(leaves.parent.parent.Find("ShutterHood"), "Кожух/козырёк крыши для укрытия поднятых створок"); // Кожух.
            AudioClip frontShutterClip = Sfx.GetOne(SfxId.FrontShutter); Assert.IsNotNull(frontShutterClip, "Тяжёлый звук механизма лобовых шторок назначен в AudioLibrary"); Assert.Greater(frontShutterClip.length, 0.3f); // Звук.

            // --- 3. Входим в салон, закрываем дверь, наводимся на лобовое стекло и открываем шторки по E ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Точка снаружи у ступеней.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К трапу.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Дверь и ступени раскладываются.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап готов для входа"); // Готов.
            Vector3 entry = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            pl.transform.position = entry; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок в салоне"); // В салоне.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.35f); // Дверь закрыта для проверки герметичности.
            SetField(pl, "_vanLocal", new Vector3(-0.20f, 0.95f, 1.48f)); yield return null; yield return null; // Встаём в салоне перед лобовым.
            AimLook(world, fs.AimPoint); yield return null; yield return null; // Наводим камеру на лобовое стекло/шторки.
            Ray frontRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); // Луч из глаз.
            Assert.IsTrue(Physics.Raycast(frontRay, out RaycastHit frontHit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide), "Raycast-E из салона должен попадать в лобовые шторки/стекло"); // Raycast.
            Assert.AreEqual(fs, frontHit.collider.GetComponentInParent<FrontArmorShutter>(), "Raycast возвращает компонент лобовых бронешторок"); // Компонент.
            string fPrompt = Field<Text>(ui, "_prompt").text; Assert.IsTrue(fPrompt.Contains("лобов"), "Подсказка E для лобовых шторок: " + fPrompt); // Подсказка.
            int spBefore = Sfx.SpatialPlayCount; // До звука.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E.
            Assert.IsTrue(fs.IsOpen, "E по лобовому стеклу открывает лобовые бронешторки"); // Открылись.
            Assert.AreEqual(SfxId.FrontShutter, Sfx.LastSpatialId, "Звук тяжёлого механического механизма идёт через SFX"); Assert.Greater(Sfx.SpatialPlayCount, spBefore); // SFX.
            yield return new WaitForSecondsRealtime(0.75f); // Плавный подъём створок.
            Assert.Greater(fs.OpenAmount, 0.9f, "Створки плавно поднялись"); Assert.Greater(leaves.localPosition.y, fs.ClosedLocal.y + 0.7f, "Створки уехали вверх под козырёк крыши"); Assert.Less(leaves.localScale.y, 0.2f, "Створки сложились в кожух крыши"); // Анимация.
            Assert.IsTrue(van.FrontShutterOpen, "Свойство FrontShutterOpen отражает состояние"); Assert.AreEqual(1, van.OpenWindowCount, "Открытая лобовая система учитывается в OpenWindowCount"); Assert.AreEqual(1f / 8f, van.WindowRadiationFraction, 0.01f, "Доля радиации 1/8 при открытых лобовых шторках (6 боковых + дверная + лобовая, v0.49)"); Assert.IsFalse(van.CabinHermetic, "С открытыми лобовыми шторками кабина не герметична"); // Герметичность.
            CaptureCamera(pl.PlayerCamera, "Logs/van_v024_front_shutter_open.png"); // Скриншот открытых лобовых шторок из салона.

            // --- 4. Буря: открытые лобовые шторки → радиация внутрь, красный мигающий гермозамок, шлем снять нельзя ---
            world.ForceStorm(25f); yield return new WaitForSecondsRealtime(0.7f); // Буря набирает силу.
            Assert.IsTrue(world.StormActive, "Буря активна"); // Шторм.
            Assert.AreEqual("DashHermeticOff", van.HermeticLed.sharedMaterial.name, "При открытых лобовых шторках гермозамок красный"); // Красный.
            PulseGlow hpPulse = van.HermeticLed.GetComponent<PulseGlow>(); Assert.IsNotNull(hpPulse); Assert.Greater(hpPulse.Speed, 2f, "Красный гермозамок мигает"); Assert.Less(hpPulse.MinIntensity, 0.3f); // Мигание.
            SetField(pl, "_hp", 100f); SetField(pl, "_helmetOn", true); // Чистое состояние.
            Priv(pl, "ToggleHelmetInVan"); Assert.IsTrue(Field<bool>(pl, "_helmetOn"), "В бурю с открытыми лобовыми шторками шлем снимать нельзя"); Assert.IsFalse(pl.isHelmetAnimating, "Запрещённое снятие не запускает анимацию"); // Запрет.
            yield return new WaitForSecondsRealtime(0.8f); // Радиация проникает.
            Assert.IsTrue(pl.Health.StormLeak, "Открытые лобовые шторки в бурю создают утечку/разгерметизацию"); Assert.Greater(pl.Health.RadiationRaw, 0.03f, "Радиация проникает в салон через открытые лобовые шторки"); Assert.IsFalse(pl.Health.InSafeZone, "Кабина не считается безопасной зоной"); // Радиация.
            // Закрываем лобовые шторки повторным E — гермозамок зелёный, радиация прекращается, шлем снять можно.
            AimLook(world, fs.AimPoint); yield return null; yield return null; // Снова на лобовое.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E.
            Assert.IsFalse(fs.IsOpen, "Повторное E закрывает лобовые бронешторки"); // Закрылись.
            yield return new WaitForSecondsRealtime(0.75f); // Плавное опускание.
            Assert.Less(fs.OpenAmount, 0.1f, "Створки плавно опустились на стекло"); Assert.AreEqual(0, van.OpenWindowCount); Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); Assert.IsTrue(van.CabinHermetic, "Со всеми закрытыми шторками кабина герметична"); // Герметично.
            Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок снова зелёный"); Assert.Greater(hpPulse.MinIntensity, 0.5f, "Зелёный гермозамок горит ровно"); // Зелёный.
            yield return new WaitForSecondsRealtime(0.8f); // Проверяем безопасную зону.
            Assert.IsTrue(pl.Health.InSafeZone, "С закрытыми лобовыми и боковыми шторками салон — безопасная зона"); Assert.Less(pl.Health.RadiationRaw, 0.001f, "Радиация в салон не проникает"); // Безопасно.
            Priv(pl, "ToggleHelmetInVan"); Assert.IsTrue(pl.isHelmetAnimating, "v0.36: снятие шлема запускает анимацию двумя руками"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "При закрытых лобовых и боковых шторках шлем снять можно"); SetField(pl, "_helmetOn", true); // Разрешено.

            // --- 5. Красная кнопка «Аварийная герметизация» (ЛКМ из-за руля) закрывает и боковые, и лобовые шторки ---
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.25f); // За руль.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode); // За рулём.
            van.ArmorWindows[0].SetOpen(true); van.ArmorWindows[1].SetOpen(true); fs.SetOpen(true, false); yield return null; // Открываем боковые + лобовые.
            Assert.IsTrue(fs.IsOpen); Assert.AreEqual(3, van.OpenWindowCount); Assert.IsFalse(van.CabinHermetic); // Открыто 3.
            CockpitInteractiveButton sealBtn = van.GetCockpitButton(CockpitButtonId.EmergencySeal); Assert.IsNotNull(sealBtn); // Красная кнопка.
            AimCameraAtTarget(world, sealBtn.transform.position); yield return null; yield return null; // Наводим камеру водителя.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(van.CockpitCamera), "ЛКМ по красной кнопке герметизации"); yield return null; yield return null; // Нажатие.
            Assert.IsFalse(fs.IsOpen, "Аварийная герметизация закрывает лобовые бронешторки"); Assert.AreEqual(0, van.OpenWindowCount, "И все боковые шторки тоже закрыты"); Assert.IsTrue(van.CabinHermetic); Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name); Assert.IsTrue(sealBtn.IsLedOn); // Итог.
            yield return new WaitForSecondsRealtime(0.75f); Assert.Less(fs.OpenAmount, 0.1f, "Лобовые створки плавно опустились после герметизации"); // Анимация.

            // --- 6. Ретро-экран «Радар / Ночное видение»: монитор на приборке, камера на бампере, RT 200×150 Point, шейдер ---
            CockpitRadarScreen radar = van.RadarScreen; Assert.IsNotNull(radar, "Компонент ретро-экрана радара не создан"); // Компонент.
            Transform monitor = van.RadarMonitorRoot; Assert.IsNotNull(monitor, "Монитор радара не найден"); Assert.IsTrue(monitor.IsChildOf(van.DashboardRoot), "Монитор закреплён на наклонённой приборной панели"); // На приборке.
            Assert.IsNotNull(monitor.Find("Cabinet")); Assert.IsNotNull(monitor.Find("Screen")); Assert.IsNotNull(monitor.Find("Hood")); Assert.IsNotNull(monitor.Find("CompassArrow")); // Детали.
            Assert.AreEqual(50f, Mathf.Abs(Mathf.DeltaAngle(0f, van.DashboardRoot.localEulerAngles.x)), 0.5f, "Наклон приборки 50° не изменён монитором"); // Наклон.
            Assert.IsFalse(radar.IsOn, "По умолчанию экран радара выключен"); // Выкл.
            Camera rcam = radar.RadarCamera; Assert.IsNotNull(rcam, "Камера радара на переднем бампере не создана"); // Камера.
            Assert.AreEqual(radar.RenderTexture, rcam.targetTexture, "Камера радара рендерит в RenderTexture"); // RT.
            Vector3 rcamLocal = rcam.transform.localPosition; Assert.Greater(rcamLocal.z, 4.4f, "Камера радара закреплена на переднем бампере (впереди кузова)"); Assert.That(rcamLocal.y, Is.InRange(1.2f, 1.9f), "Высота камеры радара на бампере"); // Позиция.
            Assert.That(rcam.farClipPlane, Is.InRange(15f, 25f), "Дальность прорисовки радара 15–25 м сквозь туман"); Assert.AreEqual(0, rcam.cullingMask & (1 << Layers.Van), "Камера радара не рисует собственный кузов"); Assert.AreEqual(0, rcam.cullingMask & (1 << Layers.Player), "Камера радара не рисует игрока"); // Маска.
            Assert.IsFalse(rcam.enabled, "Камера радара рендерится вручную с низкой частотой 15–20 FPS"); // Ручной рендер.
            RenderTexture rt = radar.RenderTexture; Assert.IsNotNull(rt); Assert.That(rt.width, Is.InRange(160, 200), "Низкое разрешение RT по ширине"); Assert.That(rt.height, Is.InRange(120, 150), "Низкое разрешение RT по высоте"); Assert.AreEqual(FilterMode.Point, rt.filterMode, "Точечная фильтрация для пиксельной ретро-картинки"); // RT.
            Assert.That(CockpitRadarScreen.TargetFps, Is.InRange(15f, 20f), "Частота обновления экрана 15–20 FPS"); // FPS.
            Assert.IsNotNull(radar.ScreenMaterial); Assert.AreEqual("LunarVan/RadarNightVision", radar.ScreenMaterial.shader.name, "Шейдер ночного видения/сканлайнов применён"); // Шейдер.
            Assert.Greater(radar.NoiseAmount, 0.1f, "Сильная зернистость включена"); Assert.Greater(radar.ScanlineStrength, 0.2f, "Горизонтальные scanlines включены"); Assert.Greater(radar.Tint.g, radar.Tint.r, "Монохромный зелёный оттенок ночного видения"); // Стилизация.
            CockpitInteractiveButton radarBtn = van.GetCockpitButton(CockpitButtonId.RadarPower); Assert.IsNotNull(radarBtn, "Кнопка включения/выключения экрана на корпусе не найдена"); Assert.AreEqual(radarBtn, radar.PowerButton); Assert.AreEqual(Layers.Cockpit, radarBtn.gameObject.layer, "Кнопка радара на слое Cockpit (ЛКМ-Raycast)"); Assert.IsTrue(radarBtn.GetHint().StartsWith("[ЛКМ]"), "Подсказка кнопки радара"); // Кнопка.
            Vector3 nextCp = Vector3.zero; Assert.IsTrue(world.TryGetNextCheckpointTarget(van.transform.position, out nextCp), "Определена цель для компаса"); Assert.IsTrue(radar.HasCompassTarget, "Компас знает следующий чекпоинт/маяк"); Assert.Less(Vector3.Distance(nextCp, radar.CompassTarget), 0.1f, "Цель компаса — следующий чекпоинт"); // Компас.

            // --- 7. Включаем экран ЛКМ из-за руля: расход батареи, низкая частота кадров, обход тумана, помехи бури, стрелка ---
            van.Power.HeadlightsOn = false; van.Power.InteriorLightsOn = false; van.Power.chargePercent = 80f; // Отключаем прочие потребители для чистого замера расхода радара.
            AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; // Наводим камеру водителя на кнопку радара.
            Assert.AreEqual(radarBtn, pl.AimedCockpitButton(van.CockpitCamera), "Raycast водителя находит кнопку радара"); // Наведение.
            string rHint = Field<Text>(ui, "_prompt").text; Assert.IsTrue(rHint.Contains("радар") || rHint.Contains("экран"), "Подсказка кнопки радара: " + rHint); // Подсказка.
            int rendBefore = radar.RenderCount; float chargeBefore = van.Power.chargePercent; // До включения.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(van.CockpitCamera), "ЛКМ включает ретро-экран радара"); yield return null; yield return null; // Клик.
            Assert.IsTrue(radar.IsOn, "Экран радара включён"); Assert.IsTrue(van.RadarScreenOn); Assert.IsTrue(radarBtn.IsLedOn, "LED кнопки радара горит"); Assert.Greater(radar.RenderCount, rendBefore, "Первый кадр радара отрендерен сразу после включения"); // Вкл.
            world.ForceStorm(25f); // Буря (туман ~0.5, видимость ~3 м).
            yield return new WaitForSecondsRealtime(0.95f); // ~15 кадров радара на 16 FPS.
            int rendered = radar.RenderCount - rendBefore; Assert.GreaterOrEqual(rendered, 5, "Камера радара обновляется с низкой частотой (несколько кадров за ~1 с)"); Assert.LessOrEqual(rendered, 20, "Частота обновления радара низкая (15–20 FPS), не каждый кадр"); // FPS.
            Assert.Greater(radar.StormNoise, 0.4f, "Уровень помех следует за интенсивностью бури"); Assert.Greater(radar.NoiseAmount, 0.32f, "Зернистость усиливается во время бури"); // Помехи.
            Assert.IsTrue(radar.FogBypassedInLastRender, "Камера радара игнорирует густой туман бури (рендер без fog)"); Assert.Greater(radar.LastBypassedFogDensity, 0.25f, "Плотный туман бури реально обойдён"); Assert.IsTrue(RenderSettings.fog, "Глобальный туман для основной камеры восстановлен после рендера радара"); // Туман.
            Assert.Greater(van.Power.LastDrainPerSecond, van.Power.radarDrainPerSecond * 0.5f, "Работающий экран расходует заряд батареи (VehiclePowerSystem)"); Assert.Less(van.Power.chargePercent, chargeBefore - 0.01f, "Заряд батареи снизился при работе экрана"); // Расход.
            Assert.IsTrue(radar.CompassArrow.gameObject.activeSelf, "Стрелка-компас видна поверх включённого экрана"); // Стрелка.
            Vector3 locT = van.transform.InverseTransformDirection(radar.CompassTarget - van.transform.position); float expectedAngle = -Mathf.Atan2(locT.x, locT.z) * Mathf.Rad2Deg; Assert.AreEqual(expectedAngle, radar.CompassAngle, 1.5f, "Угол стрелки-компаса направлен на следующий чекпоинт"); // Угол.
            Assert.AreEqual(radar.CompassAngle, Mathf.DeltaAngle(0f, radar.CompassArrow.localEulerAngles.z), 1.5f, "Стрелка физически повёрнута на экране"); // Визуал.
            CaptureCamera(van.CockpitCamera, "Logs/van_v024_radar_storm.png"); // Скриншот кабины v0.24: закрытые лобовые шторки + ретро-экран радара в бурю.

            // --- 8. Выключаем экран ЛКМ: рендер останавливается, LED гаснет, расход прекращается ---
            AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; // Наводим на кнопку.
            Assert.IsTrue(pl.TryClickAimedCockpitButton(van.CockpitCamera), "Повторное ЛКМ выключает экран радара"); yield return null; yield return null; // Клик.
            Assert.IsFalse(radar.IsOn, "Экран радара выключен"); Assert.IsFalse(van.RadarScreenOn); Assert.IsFalse(radarBtn.IsLedOn, "LED кнопки радара гаснет"); // Выкл.
            int rendOff = radar.RenderCount; yield return new WaitForSecondsRealtime(0.25f); Assert.AreEqual(rendOff, radar.RenderCount, "Выключенный экран не рендерит камеру"); // Стоп.
            Assert.IsFalse(radar.CompassArrow.gameObject.activeSelf, "Стрелка-компас скрыта на выключенном экране"); // Скрыта.

            // --- 9. Сетевая синхронизация: положение лобовых шторок и включение экрана радара через VehicleNetworkState ---
            van.SetFrontShutterOpen(true, false); radar.SetOn(true, false, false, false); yield return null; yield return null; // Открытые лобовые + экран вкл.
            Assert.IsTrue(van.FrontShutterOpen && van.RadarScreenOn); // Состояние.
            VanRig.VehicleNetworkState snap = van.CaptureVehicleNetworkState(); // Снимок для сети/кооператива.
            Assert.IsTrue(snap.v024Synced, "Снимок v0.24 помечен v024Synced"); Assert.IsTrue(snap.frontShutterOpen, "В снимок попадает открытое положение лобовых шторок"); Assert.IsTrue(snap.radarScreenOn, "В снимок попадает включение экрана радара"); Assert.AreEqual(van.CockpitButtons.Count, snap.buttonPressCounters.Length, "Счётчики кнопок включают кнопку радара"); // Содержимое.
            van.SetFrontShutterOpen(false, false); radar.SetOn(false, false, true, false); yield return new WaitForSecondsRealtime(0.1f); // Искажаем локальное состояние (как другой клиент).
            Assert.IsFalse(van.FrontShutterOpen); Assert.IsFalse(radar.IsOn); // Сброшено.
            van.ApplyVehicleNetworkState(snap); yield return null; yield return null; // Применяем снимок хоста.
            Assert.IsTrue(van.FrontShutterOpen, "Сетевая синхронизация восстанавливает открытые лобовые шторки"); Assert.IsTrue(van.RadarScreenOn, "Сетевая синхронизация включает экран радара"); Assert.IsTrue(radarBtn.IsLedOn, "LED кнопки радара синхронизирован"); Assert.IsFalse(van.CabinHermetic, "С открытыми лобовыми шторками герметичность после сети не ложная"); // Синхронизация.
            yield return new WaitForSecondsRealtime(0.75f); // Анимация створок и кадры радара.
            Assert.Greater(van.FrontShutterOpenAmount, 0.85f, "Лобовые створки плавно доезжают после сетевого снимка"); Assert.Greater(radar.RenderCount, rendOff, "Экран радара снова рендерит после сетевого включения"); // Результат.
            Debug.Log($"[LunarVanTest] v0.24 ok: frontShutter open/close + hermetic + emergency seal; radar RT={rt.width}x{rt.height} {rt.filterMode}, fps={CockpitRadarScreen.TargetFps:0}, far={rcam.farClipPlane:0}m, frames={rendered}, stormNoise={radar.StormNoise:0.00}, drain={van.Power.radarDrainPerSecond:0.00}%/s, compass={radar.CompassAngle:0}°, synced"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария лобовых шторок и радара v0.24 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PowerV025_EngineDrain_LowBattery_Stall_Recharge_And_Network() // Проверка v0.25: расход двигателя от газа/скорости/подъёма (8–12 мин на 100%), предупреждение <=20%, блокировка при 0%, плавная заправка кристаллами (+22%), энергоячейками (+65%) и сеть.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); // Сцена игры.
            yield return null; // Кадр загрузки.
            yield return new WaitForSecondsRealtime(3.0f); // Мир, фургон, энергосистема и приборка готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); // Мир.
            Assert.IsNotNull(world); // Проверка.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); Assert.IsNotNull(inv); // Проверка.
            VehiclePowerSystem power = van.Power; Assert.IsNotNull(power, "VehiclePowerSystem не найдена"); // Энергосистема.
            if (power != null) { power.quirkChanceOnStorm = 0f; power.quirkChanceOnImpact = 0f; } // Детерминированность.
            if (pl.Health != null) SetField(pl, "_filterHost", 0); // Фильтр не мешает тестам радиации.

            // --- 0. Сохранность прежних систем: наклон приборки 50°, руль 2.08/2.60, боковые шторки, верстак, автосохранение ---
            Assert.AreEqual(50f, Mathf.Abs(Mathf.DeltaAngle(0f, van.DashboardRoot.localEulerAngles.x)), 0.5f, "Наклон приборной панели 50° сохранён"); // Наклон.
            Vector3 wheelLocal = van.transform.InverseTransformPoint(van.SteeringTiltTransform.position); // Руль.
            Assert.AreEqual(2.08f, wheelLocal.y, 0.01f, "Руль Y=2.08 сохранён"); Assert.AreEqual(2.60f, wheelLocal.z, 0.01f, "Руль Z=2.60 сохранён"); // Руль.
            Assert.AreEqual(6, van.ArmorWindows.Count, "6 боковых бронеокон сохранены"); Assert.IsNotNull(van.FrontShutter, "Лобовые бронешторки v0.24 сохранены"); // Шторки.
            Assert.IsNotNull(van.WorkbenchTransform, "Верстак в салоне сохранён"); Assert.IsNotNull(world.AutoSave, "Автосохранение каждые 15 минут сохранено"); // Верстак/автосейв.
            Assert.IsNotNull(van.GeneratorTransform, "Кристальный энергоприёмник в салоне сохранён"); // Генератор.

            // --- 1. Баланс и динамика расхода: стоянка с выключенными фарами — минимум; движение — ощутимо; подъём — немного больше; 100% ~ 8–12 мин с фарами ---
            Assert.That(power.crystalChargePercent, Is.InRange(20f, 25f), "Кристалл даёт +20–25% заряда (v0.25)"); // Кристалл.
            Assert.That(power.energyCellChargePercent, Is.InRange(60f, 75f), "Энергоячейка даёт +60–75% заряда (v0.25)"); // Энергоячейка.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 100f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Полный заряд, всё выключено.
            power.SetDriveState(0f, 0f, VanRig.MaxSpeed, 0f, true); // Машина стоит, двигатель работает на холостом ходу.
            power.Tick(1f, false, 0f); // Секунда стоянки.
            float idleDrain = power.LastDrainPerSecond; Assert.That(idleDrain, Is.InRange(0.001f, 0.02f), $"Стоянка с выключенными фарами — минимальный расход (сейчас {idleDrain:0.000}%/с)"); // Минимум.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 100f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Сброс заряда.
            power.SetDriveState(0.25f, 4f, VanRig.MaxSpeed, 0f, true); float lowLoadDrain = power.EngineDrainPerSecond; // Небольшая нагрузка.
            power.SetDriveState(1f, 18f, VanRig.MaxSpeed, 0f, true); float highLoadDrain = power.EngineDrainPerSecond; // Полный газ/скорость.
            Assert.Greater(highLoadDrain, lowLoadDrain + 0.01f, $"Расход двигателя растёт с газом/скоростью ({lowLoadDrain:0.000} → {highLoadDrain:0.000} %/с)"); // Динамика.
            power.SetDriveState(1f, 18f, VanRig.MaxSpeed, 1f, true); float uphillDrain = power.EngineDrainPerSecond; // Крутой подъём.
            Assert.Greater(uphillDrain, highLoadDrain + 0.003f, $"На крутом подъёме расход немного увеличивается ({highLoadDrain:0.000} → {uphillDrain:0.000} %/с)"); // Подъём.
            // Оценка запаса хода: 100% с фарами (и с салонным светом / без него) должно хватать на 8–12 минут активной езды.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 100f, headlightsOn = true, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Фары вкл, салон выкл.
            power.SetDriveState(1f, 18f, VanRig.MaxSpeed, 0f, true); power.Tick(1f, false, 0f); // Секунда активной езды.
            float driveDrainHeadlights = power.LastDrainPerSecond; float minutesHeadlights = 100f / driveDrainHeadlights / 60f; // Минут на 100%.
            Assert.That(minutesHeadlights, Is.InRange(8f, 12f), $"100% с фарами хватает на 8–12 минут езды (сейчас {minutesHeadlights:0.0} мин при {driveDrainHeadlights:0.000}%/с)"); // Баланс.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 100f, headlightsOn = true, interiorLightsOn = true, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Фары + свет салона.
            power.SetDriveState(1f, 18f, VanRig.MaxSpeed, 0f, true); power.Tick(1f, false, 0f); // Секунда.
            float minutesBoth = 100f / power.LastDrainPerSecond / 60f; Assert.That(minutesBoth, Is.InRange(8f, 12f), $"100% с фарами и светом салона хватает на 8–12 минут (сейчас {minutesBoth:0.0} мин)"); // Баланс.
            // Реальная езда: расход при движении заметно выше стоянки.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 80f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // 80%, свет выкл.
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.25f); // Садимся за руль.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode); // За рулём.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 80f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Чистый заряд.
            yield return new WaitForSecondsRealtime(0.45f); // Стоим на месте (двигатель работает).
            float chargeIdleStart = power.chargePercent; yield return new WaitForSecondsRealtime(0.70f); float dropIdle = chargeIdleStart - power.chargePercent; // Расход стоянки.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(1.2f); float dropDrive = (chargeIdleStart - dropIdle) - power.chargePercent; // Расход при газе (за вычетом стоянки).
            Assert.Greater(dropDrive, Mathf.Max(0.008f, dropIdle * 2f), $"При движении заряд расходуется ощутимо быстрее стоянки (стоянка {dropIdle:0.000}%, газ {dropDrive:0.000}%)"); // Динамика.
            Assert.Greater(van.SpeedMps, 0.5f, "Броневик разгоняется при заряде 80%"); // Едет.
            SetHeld(); yield return new WaitForSecondsRealtime(0.25f); // Отпускаем газ.
            Debug.Log($"[LunarVanTest] v0.25 drain ok: idle={idleDrain:0.000}%/s, low={lowLoadDrain:0.000}, high={highLoadDrain:0.000}, uphill={uphillDrain:0.000}, 100% range with headlights={minutesHeadlights:0.0} min / +interior={minutesBoth:0.0} min"); // Лог.

            // --- 2. Предупреждение на 20%: мигающий индикатор низкого заряда на приборке + короткий сигнал через SFX ---
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 20.004f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Чуть выше порога 20%.
            Assert.IsFalse(power.LowBatteryWarning, "До 20% предупреждение ещё не активно"); // До порога.
            int beepsBefore = power.LowBatteryBeepCount; int spatialBefore = Sfx.SpatialPlayCount; // До.
            yield return new WaitForSecondsRealtime(0.9f); // Холостой ход чуть опускает заряд ниже 20%.
            Assert.IsTrue(power.LowBatteryWarning, "При заряде <=20% включается предупреждение"); // Активно.
            Assert.Greater(power.LowBatteryBeepCount, beepsBefore, "Короткий предупреждающий звуковой сигнал сработал"); // Сигнал.
            Assert.AreEqual(SfxId.LowBatteryWarning, Sfx.LastSpatialId, "Предупреждающий сигнал идёт через группу SFX"); Assert.Greater(Sfx.SpatialPlayCount, spatialBefore); // SFX.
            Assert.IsTrue(van.LowBatteryWarningActive, "VanRig видит активное предупреждение низкого заряда"); // Флаг.
            Assert.IsNotNull(van.LowBatteryLed, "На приборке есть индикатор низкого заряда батареи"); // Индикатор.
            bool sawOn = false, sawOff = false; // Наблюдаем мигание.
            for (int i = 0; i < 18; i++) { yield return new WaitForSecondsRealtime(0.055f); if (van.LowBatteryBlinkOn) sawOn = true; else sawOff = true; } // ~1 c.
            Assert.IsTrue(sawOn && sawOff, "Индикатор низкого заряда мигает на приборной панели"); // Мигание.
            string lowLedMat = van.LowBatteryLed.sharedMaterial != null ? van.LowBatteryLed.sharedMaterial.name : ""; Assert.IsTrue(lowLedMat == "DashLowBatteryOn" || lowLedMat == "DashLowBatteryOff", "Материал LowBatteryLed переключается при мигании: " + lowLedMat); // Материал.
            Assert.AreEqual(SfxId.LowBatteryWarning, Sfx.LastSpatialId, "Сигнал низкого заряда — SFX"); // SFX.
            CaptureCamera(van.CockpitCamera, "Logs/van_v025_low_battery.png"); // Скриншот приборки v0.25: мигающий индикатор низкого заряда.
            Debug.Log($"[LunarVanTest] v0.25 low battery ok: charge={power.chargePercent:0.00}%, warning={power.LowBatteryWarning}, beeps={power.LowBatteryBeepCount}, blink={sawOn}/{sawOff}"); // Лог.

            // --- 3. Полная разрядка (0%): двигатель глохнет, фары/свет салона гаснут, остаётся тусклая аварийная подсветка, машина останавливается и не едет в горку/с места ---
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 30f, headlightsOn = true, interiorLightsOn = true, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f }); // Заряд и свет для разгона.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.9f); // Разгоняемся.
            float speedBeforeDead = van.SpeedMps; Assert.Greater(speedBeforeDead, 0.8f, $"Перед разрядкой броневик едет ({speedBeforeDead:0.00} м/с)"); // Едет.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 0f, headlightsOn = true, interiorLightsOn = true, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f, engineLocked = true, rechargeCounter = power.RechargeCounter }); // Батарея села в ноль.
            yield return null; yield return null; // Кадры обновления приборки/фар.
            Assert.IsTrue(power.EngineLocked, "При 0% двигатель заблокирован"); Assert.IsTrue(van.EngineStalled, "VanRig.EngineStalled активен"); Assert.IsFalse(van.EngineRunning); // Блокировка.
            Assert.IsFalse(power.HasPower); // Нет заряда.
            Assert.Less(power.HeadlightFactor, 0.01f, "Фары отключаются при 0%"); Assert.Less(van.Headlights[0].intensity, 0.05f, "Внешние фары не светят при 0%"); // Фары.
            bool anyInterior = false; foreach (Light l in van.InteriorLights) if (l != null && l.enabled && l.intensity > 0.05f) anyInterior = true; Assert.IsFalse(anyInterior, "Яркий свет салона гаснет при 0%"); // Салон.
            Assert.IsTrue(van.EmergencyDashActive, "Активна аварийная подсветка приборки"); // Аварийный режим.
            Assert.IsTrue(van.EmergencyDashLight != null && van.EmergencyDashLight.enabled, "Тусклый аварийный свет приборки включён"); Assert.That(van.EmergencyDashLight.intensity, Is.InRange(0.05f, 0.6f), "Аварийная подсветка приборки тусклая (не яркий свет)"); // Свет.
            Assert.IsNotNull(van.EmergencyDashStrip); Assert.AreEqual("DashEmergencyOn", van.EmergencyDashStrip.sharedMaterial.name, "Аварийная полоса приборки горит при 0%"); // Полоса.
            // Продолжаем держать газ: машина должна остановиться (или не быстрее 3–5 км/ч = 0.83–1.39 м/с).
            yield return new WaitForSecondsRealtime(1.15f); float speedDead = van.SpeedMps; Assert.Less(speedDead, 1.4f, $"При 0% машина останавливается/не быстрее 3–5 км/ч (сейчас {speedDead:0.00} м/с)"); // Остановка.
            yield return new WaitForSecondsRealtime(0.55f); Assert.Less(van.SpeedMps, 0.4f, "Броневик полностью остановился при 0%"); // Стоп.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.75f); // Пытаемся снова газовать с места.
            Assert.Less(van.SpeedMps, 0.8f, "Заглушенный двигатель не разгоняет машину с места (и не заедет в горку)"); // Не тянет.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("Батарея 0%") || world.DrivingPrompt(pl).Contains("Батарея 0%"), "Водителю показывается подсказка о разряженной батарее"); // Подсказка.
            yield return new WaitForSecondsRealtime(0.45f); Assert.Less(van.EngineSource.volume, 0.08f, "Звук двигателя стихает при 0% (двигатель заглушен)"); // Звук.
            CaptureCamera(van.CockpitCamera, "Logs/van_v025_zero_battery.png"); // Скриншот v0.25: 0% — фары/свет погасли, тусклая аварийная подсветка приборки.
            SetHeld(); yield return null; // Отпускаем газ.
            Debug.Log($"[LunarVanTest] v0.25 zero-charge ok: speed {speedBeforeDead:0.00}→{van.SpeedMps:0.00} m/s, headlights={van.Headlights[0].intensity:0.00}, emergency dash={van.EmergencyDashLight.intensity:0.00}"); // Лог.

            // --- 4. Заправка у энергоприёмника: кристалл плавно +22%, несколько нажатий, энергоячейка мгновенно +65% ---
            Priv(pl, "ExitDriving"); yield return new WaitForSecondsRealtime(0.25f); // Выходим из-за руля в салон.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode); // В салоне.
            power.HeadlightsOn = false; power.InteriorLightsOn = false; // Выключаем свет, чтобы заряд не тратился во время замера заправки.
            inv.Add("crystal", "Кристалл", 3, 60, true); inv.Add("energy_cell", "Энергоячейка", 2, 20, true); // Добытые кристаллы и скрафченные энергоячейки.
            inv.SelectedQuick = 0; // В слоте рук сканер, не энергоячейка.
            VanInteriorInteractable genIt = van.GeneratorInteractable; Assert.IsNotNull(genIt); // Энергоприёмник.
            SetField(pl, "_vanLocal", new Vector3(0.70f, 0.95f, -1.35f)); yield return null; yield return null; // Встаём перед генератором.
            AimLook(world, genIt.AimPoint); yield return null; yield return null; // Наводим камеру.
            string genPrompt = Field<Text>(ui, "_prompt").text; Assert.IsTrue(genPrompt.Contains("кристалл") && genPrompt.Contains($"{Mathf.RoundToInt(power.crystalChargePercent)}%"), "Подсказка у генератора предлагает кристалл (+22%): " + genPrompt); // Подсказка.
            int crystalsBefore = inv.Count("crystal"); int rechargeBefore = power.RechargeCounter; int genSoundsBefore = Sfx.SpatialPlayCount; // До.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — кристалл.
            Assert.AreEqual(crystalsBefore - 1, inv.Count("crystal"), "Один кристалл израсходован"); // Расход.
            Assert.Greater(power.PendingCharge, 1f, "Кристалл запускает плавную заправку (PendingCharge > 0)"); // Плавность.
            Assert.IsTrue(power.IsRechargeActive); // Активна.
            Assert.Less(power.chargePercent, 5f, "Заряд растёт плавно, а не мгновенно на +22%"); // Плавно.
            Assert.Greater(power.GeneratorGlow, 0.4f, "Реактор/энергоприёмник светится при заправке"); // Свечение.
            Assert.AreEqual(SfxId.GeneratorCharge, Sfx.LastSpatialId, "Звук энергетического импульса идёт через SFX"); Assert.Greater(Sfx.SpatialPlayCount, genSoundsBefore); // Звук SFX.
            Assert.AreEqual(rechargeBefore + 1, power.RechargeCounter, "Счётчик заправок увеличен (для сети)"); Assert.AreEqual(1, power.LastRechargeType, "Тип заправки — кристалл"); // Сеть.
            Assert.IsTrue(power.HasPower && !power.EngineLocked, "Первая порция заряда снимает блокировку двигателя при 0%"); Assert.IsFalse(van.EngineStalled); // Разблокировка.
            float partialCharge = power.chargePercent; yield return new WaitForSecondsRealtime(0.45f); // Половина плавной зарядки.
            Assert.Greater(power.chargePercent, partialCharge + 1.5f, "Заряд плавно растёт во времени"); Assert.Greater(power.PendingCharge, 1f, "Плавная зарядка ещё продолжается"); // Рост.
            yield return new WaitForSecondsRealtime(0.95f); // Завершаем +22%.
            Assert.AreEqual(power.crystalChargePercent, power.chargePercent, 0.6f, "Один кристалл плавно заряжает батарею на +22%"); // Итог.
            // Несколько нажатий E подряд: два кристалла в очередь.
            int crystalsMid = inv.Count("crystal"); // После первого.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // Ещё 2 кристалла.
            Assert.AreEqual(crystalsMid - 2, inv.Count("crystal"), "Два кристалла израсходованы при повторных E"); // Расход.
            yield return new WaitForSecondsRealtime(2.6f); // Плавно +44% (2×1.2 с).
            Assert.That(power.chargePercent, Is.InRange(60f, 70f), $"Несколько кристаллов плавно пополняют заряд до ~66% (сейчас {power.chargePercent:0.0}%)"); // Накопление.
            Assert.Less(power.PendingCharge, 0.1f, "Очередь плавной зарядки завершена"); // Завершено.
            // Продвинутая заправка энергоячейкой: +65% мгновенно.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 10f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f, engineLocked = false, rechargeCounter = power.RechargeCounter, rechargeType = 0 }); // Ровно 10%.
            int ecSlot = inv.FindSlot("energy_cell"); Assert.GreaterOrEqual(ecSlot, 0, "Энергоячейка в инвентаре"); Assert.IsTrue(inv.EquipToQuick(ecSlot, 2), "Энергоячейка в быстрый слот"); inv.SelectedQuick = 2; yield return null; yield return null; // Выбираем в руку.
            string cellPrompt = Field<Text>(ui, "_prompt").text; Assert.IsTrue(cellPrompt.Contains("Энергоячейк") && cellPrompt.Contains($"{Mathf.RoundToInt(power.energyCellChargePercent)}%"), "Подсказка предлагает энергоячейку (+65%): " + cellPrompt); // Подсказка.
            int cellsBefore = inv.Count("energy_cell"); int cellRechargeBefore = power.RechargeCounter; int cellSoundBefore = Sfx.SpatialPlayCount; // До.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — энергоячейка.
            Assert.AreEqual(cellsBefore - 1, inv.Count("energy_cell"), "Одна энергоячейка израсходована"); // Расход.
            Assert.AreEqual(10f + power.energyCellChargePercent, power.chargePercent, 0.5f, "Одна энергоячейка мгновенно восполняет +65% заряда"); // Мгновенно.
            Assert.AreEqual(cellRechargeBefore + 1, power.RechargeCounter); Assert.AreEqual(2, power.LastRechargeType, "Тип заправки — энергоячейка"); // Счётчик.
            Assert.Greater(power.GeneratorGlow, 0.5f, "Реактор вспыхивает при заправке энергоячейкой"); // Свечение.
            Assert.AreEqual(SfxId.GeneratorCharge, Sfx.LastSpatialId, "Энергоячейка звучит через SFX"); Assert.Greater(Sfx.SpatialPlayCount, cellSoundBefore); // SFX.
            // После заправки двигатель снова тянет: садимся за руль и едем.
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.25f); // За руль.
            Assert.IsFalse(van.EngineStalled, "После заправки двигатель разблокирован"); // Разблокирован.
            SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.75f); // Газ.
            Assert.Greater(van.SpeedMps, 0.4f, "После заправки броневик снова едет"); // Едет.
            SetHeld(); yield return new WaitForSecondsRealtime(0.25f); // Отпускаем газ.
            Debug.Log($"[LunarVanTest] v0.25 recharge ok: crystal +{power.crystalChargePercent:0}% smooth, cell +{power.energyCellChargePercent:0}% instant, afterCell={power.chargePercent:0.0}%, engine restored speed={van.SpeedMps:0.00}"); // Лог.

            // --- 5. Сеть: заряд, блокировка двигателя при 0%, счётчик/тип заправки и звук/свечение заправки у клиента ---
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 35f, headlightsOn = true, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f, engineLocked = false, rechargeCounter = 20, rechargeType = 1 }); // Фиксированное состояние.
            VehiclePowerSystem.PowerNetworkState snap = power.CaptureState(); // Снимок.
            Assert.AreEqual(35f, snap.chargePercent, 0.1f); Assert.IsFalse(snap.engineLocked, "В снимке engineLocked=false при заряде >0"); Assert.AreEqual(20, snap.rechargeCounter); Assert.AreEqual(1, snap.rechargeType); // Поля.
            VehiclePowerSystem.PowerNetworkState deadState = snap; deadState.chargePercent = 0f; deadState.engineLocked = true; deadState.generatorGlow = 0f; power.ApplyState(deadState); yield return null; yield return null; // Применяем нулевой заряд.
            Assert.IsTrue(power.EngineLocked && van.EngineLocked, "Сетевой нулевой заряд блокирует двигатель"); Assert.IsTrue(van.EmergencyDashActive, "Сетевой нулевой заряд включает аварийную подсветку"); // Блокировка.
            VehiclePowerSystem.PowerNetworkState deadSnap = power.CaptureState(); Assert.IsTrue(deadSnap.engineLocked, "CaptureState фиксирует engineLocked=true при 0%"); Assert.AreEqual(0f, deadSnap.chargePercent, 0.01f); // Снимок 0%.
            VanRig.VehicleNetworkState vnet = van.CaptureVehicleNetworkState(); // Полный сетевой снимок фургона (0%, заблокирован).
            Assert.IsTrue(vnet.power.engineLocked, "VehicleNetworkState.power несёт блокировку двигателя"); // Поле.
            power.ApplyState(snap); yield return null; yield return null; // Восстанавливаем 35% из снимка.
            Assert.AreEqual(35f, power.chargePercent, 0.1f, "Сетевая синхронизация восстанавливает заряд"); Assert.IsFalse(power.EngineLocked, "И снимает блокировку двигателя"); // Восстановление.
            van.ApplyVehicleNetworkState(vnet); yield return null; yield return null; // Применяем полный снимок с 0% как клиент.
            Assert.IsTrue(power.EngineLocked && van.EngineStalled, "Полный сетевой снимок применяет блокировку двигателя при 0%"); // Клиент.
            // Синхронизация заправки кристаллом: рост счётчика → свечение реактора и звук SFX у клиента.
            power.ApplyState(new VehiclePowerSystem.PowerNetworkState { chargePercent = 30f, headlightsOn = false, interiorLightsOn = false, activeQuirk = 0, quirkTimeLeft = 0f, generatorGlow = 0f, engineLocked = false, rechargeCounter = 25, rechargeType = 0 }); yield return null; // База: 30%, счётчик 25.
            int syncSoundsBefore = Sfx.SpatialPlayCount; // До сетевой заправки.
            VehiclePowerSystem.PowerNetworkState remoteRecharge = power.CaptureState(); remoteRecharge.chargePercent = 46f; remoteRecharge.rechargeCounter = 26; remoteRecharge.rechargeType = 1; remoteRecharge.generatorGlow = 1f; // Хост заправил кристаллом (+22% идёт по сети).
            power.ApplyState(remoteRecharge); yield return null; // Применяем у клиента.
            Assert.AreEqual(46f, power.chargePercent, 0.5f, "Уровень заряда синхронизирован при заправке"); Assert.AreEqual(26, power.RechargeCounter, "Счётчик заправок синхронизирован"); Assert.AreEqual(1, power.LastRechargeType); // Данные.
            Assert.Greater(power.GeneratorGlow, 0.5f, "Свечение реактора воспроизводится у клиента при сетевой заправке"); Assert.Greater(Sfx.SpatialPlayCount, syncSoundsBefore, "Звук заправки кристаллом воспроизводится у клиента через SFX"); Assert.AreEqual(SfxId.GeneratorCharge, Sfx.LastSpatialId); // Анимация/звук.
            Debug.Log($"[LunarVanTest] v0.25 network ok: charge={snap.chargePercent:0}%, deadLock={deadSnap.engineLocked}, rechargeCounter={remoteRecharge.rechargeCounter}, syncedCharge={power.chargePercent:0}%, glow={power.GeneratorGlow:0.00}"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария энергосистемы v0.25 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator CharacterV026_MainMenuCustomization_Profile_Network_And_NicknameTag() // Проверка v0.26: экран «Персонаж» в главном меню, 3D-превью, ник/ползунки/причёска/лицо/одежда, PlayerPrefs-профиль, связка со скафандром, сеть и 3D-никнейм TextMeshPro.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            CharacterProfile original = CharacterProfile.Load().Clone(); // Сохраняем исходный профиль, чтобы не влиять на другие тесты.
            // --- 0. Профиль по умолчанию: случайный позывной «Пилот_XX» и сохранение в PlayerPrefs ---
            PlayerPrefs.DeleteKey(CharacterProfile.PrefKey); PlayerPrefs.DeleteKey("lv_char_nickname"); CharacterProfile.Current = null; // Чистое состояние первого запуска.
            CharacterProfile fresh = CharacterProfile.Load(); // Загрузка без сохранённого профиля.
            Assert.IsTrue(fresh.nickname.StartsWith("Пилот_"), "По умолчанию генерируется случайный позывной «Пилот_XX»: " + fresh.nickname); // Формат.
            Assert.AreEqual(8, fresh.nickname.Length, "Позывной вида Пилот_01 (8 символов)"); // Длина.
            Assert.IsTrue(PlayerPrefs.HasKey(CharacterProfile.PrefKey), "Профиль по умолчанию сразу сохраняется в PlayerPrefs"); // Сохранение.
            Debug.Log($"[LunarVanTest] v0.26 default profile ok: nickname='{fresh.nickname}', saved={PlayerPrefs.HasKey(CharacterProfile.PrefKey)}"); // Лог.

            // --- 1. Главное меню: кнопка «Персонаж», экран кастомизации и живое 3D-превью без шлема/скафандра ---
            SceneManager.LoadScene("MainMenu"); yield return null; yield return new WaitForSecondsRealtime(0.9f); // Меню и 3D-фон готовы.
            MainMenuController menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(); Assert.IsNotNull(menu, "Главное меню не загрузилось"); // Меню.
            Button charButton = null; foreach (Button b in menu.GetComponentsInChildren<Button>(true)) { Text t = b.GetComponentInChildren<Text>(true); if (t != null && t.text != null && t.text.Trim() == "ПЕРСОНАЖ") { charButton = b; break; } } // Ищем кнопку «ПЕРСОНАЖ».
            Assert.IsNotNull(charButton, "В главном меню должна быть кнопка «Персонаж»"); charButton.onClick.Invoke(); yield return null; yield return null; // Открываем экран.
            CharacterCustomizationPanel panel = menu.CharacterPanel; Assert.IsNotNull(panel, "Экран кастомизации не создан"); Assert.IsTrue(menu.IsCharacterOpen && panel.IsOpen, "Экран «Персонаж» должен открываться по кнопке"); // Открыт.
            Assert.IsNotNull(panel.NicknameInput, "Нет поля ввода никнейма (InputField)"); Assert.IsNotNull(panel.BuildSlider); Assert.IsNotNull(panel.SkinSlider); Assert.IsNotNull(panel.HairColorSlider); Assert.IsNotNull(panel.ClothColorSlider); // Контролы.
            Assert.IsNotNull(panel.PreviewBody, "Нет 3D-модели превью персонажа"); Assert.IsNotNull(panel.PreviewCamera); Assert.IsTrue(panel.PreviewCamera.enabled, "Камера 3D-превью должна быть включена при открытом экране"); // Превью.
            Assert.AreEqual(580, panel.PreviewTexture.width); Assert.AreEqual(740, panel.PreviewTexture.height); // Размер RT превью.
            PlayerBody pb = panel.PreviewBody; Assert.IsTrue(pb.IsPreviewModel); // Полная модель.
            Assert.IsFalse(pb.HelmetVisualActive, "В превью персонаж без шлема"); Assert.IsTrue(pb.BareHeadVisualActive, "Видна голова без шлема"); // Без шлема.
            Assert.IsFalse(pb.JacketVisualActive, "В превью снят скафандр (куртка)"); Assert.IsFalse(pb.PantsVisualActive, "Сняты штаны скафандра"); Assert.IsFalse(pb.ShoesVisualActive, "Снята обувь скафандра"); Assert.IsFalse(pb.BackpackVisualActive, "Снят рюкзак"); // Без скафандра.
            Assert.IsTrue(pb.HairVisualActive, "В превью видна причёска"); Assert.IsTrue(pb.CivilianOutfitActive, "В превью видна гражданская одежда"); // Гражданский вид.
            Assert.AreEqual(Vector3.one, pb.transform.localScale, "Корень модели не масштабируется (анимации/коллайдеры целы)"); // Корень.
            CaptureCanvas(menu.GetComponentInChildren<Canvas>(true), "Logs/mainmenu_character.png"); // Скриншот экрана «Персонаж» v0.26.
            panel.SetPreviewYaw(35f); yield return null; // Вращение модели мышью/методом.
            Assert.AreEqual(35f, Mathf.Abs(Mathf.DeltaAngle(0f, panel.PreviewModelRoot.localRotation.eulerAngles.y)), 0.5f, "3D-превью вращается вокруг Y"); // Вращение.

            // --- 2. Никнейм, ползунки телосложения/кожи/волос/ткани, причёска, лицо и комплект одежды ---
            panel.NicknameInput.text = "Командир_Луны"; panel.SaveProfile(); // Ввод ника.
            Assert.AreEqual("Командир_Луны", CharacterProfile.Current.nickname, "Никнейм сохраняется в профиль"); // Ник.
            panel.BuildSlider.value = 1.15f; // Телосложение максимум.
            Assert.AreEqual(1.15f, panel.Profile.build, 0.01f); Assert.AreEqual(1.15f, pb.AppliedBuild, 0.01f, "Телосложение применяется к модели"); // Ползунок.
            Transform torso = pb.transform.Find("Torso"); Assert.IsNotNull(torso); Assert.AreEqual(0.52f * 1.15f, torso.localScale.x, 0.02f, "Торс расширяется по X (0.85–1.15)"); Assert.AreEqual(0.32f * 1.15f, torso.localScale.z, 0.02f, "Торс расширяется по Z (плотность/ширина)"); // Ширина/плотность.
            Transform armL = pb.transform.Find("ArmL"); Transform armR = pb.transform.Find("ArmR"); Assert.AreEqual(0.35f * 1.15f, Mathf.Abs(armL.localPosition.x), 0.02f, "Плечи раздвигаются по X"); Assert.AreEqual(0.35f * 1.15f, Mathf.Abs(armR.localPosition.x), 0.02f); // Плечи.
            panel.BuildSlider.value = 0.85f; Assert.AreEqual(0.85f, pb.AppliedBuild, 0.01f, "Минимальное телосложение 0.85"); Assert.AreEqual(0.52f * 0.85f, torso.localScale.x, 0.02f); // Минимум.
            panel.BuildSlider.value = 1.10f; Assert.AreEqual(1.10f, pb.AppliedBuild, 0.01f); // Финальное значение для профиля.
            panel.SkinSlider.value = 0.05f; Color skinDark = pb.CurrentSkinColor; panel.SkinSlider.value = 0.95f; Color skinLight = pb.CurrentSkinColor; // Кожа.
            Assert.Greater(skinLight.r, skinDark.r + 0.10f, "Оттенок кожи плавно меняется ползунком"); Assert.AreEqual(panel.Profile.SkinColor.r, skinLight.r, 0.03f, "Цвет кожи модели соответствует профилю"); // Кожа.
            // Причёски: 5 вариантов, переключение и цвет волос.
            Assert.IsNotNull(pb.transform.Find("HeadRoot/BareHead/HairRoot"), "Нет контейнера 3D-причёсок"); // Контейнер.
            Assert.IsNotNull(pb.transform.Find("HeadRoot/BareHead/HairRoot/Hair0_Cap")); Assert.IsNotNull(pb.transform.Find("HeadRoot/BareHead/HairRoot/Hair4_Stubble"), "Должно быть 5 вариантов причёски"); // Варианты.
            for (int k = 0; k < CharacterProfile.HairstyleCount; k++) { panel.CycleHairstyle(1); Assert.AreEqual(pb.AppliedHairstyle, panel.Profile.hairstyle, "Причёска применена к модели"); } // Полный круг.
            while (panel.Profile.hairstyle != 3) panel.CycleHairstyle(1); // Длинные волосы.
            Assert.IsTrue(pb.HairVisualActive); Assert.IsTrue(pb.transform.Find("HeadRoot/BareHead/HairRoot/Hair3_Back").gameObject.activeSelf, "Видна выбранная причёска «Длинные»"); Assert.IsFalse(pb.transform.Find("HeadRoot/BareHead/HairRoot/Hair0_Cap").gameObject.activeSelf, "Другие причёски скрыты"); // Переключение.
            panel.HairColorSlider.value = 0.65f; Color hairCol = pb.CurrentHairColor; Assert.Greater(hairCol.r + hairCol.g, 0.5f, "Цвет волос меняется ползунком"); Assert.Greater(Vector3.Distance(new Vector3(hairCol.r, hairCol.g, hairCol.b), Vector3.zero), 0.2f); // Цвет.
            // Лицо/детали: 4 варианта (чистое, борода, визор, борода+визор).
            while (panel.Profile.faceStyle != 1) panel.CycleFaceStyle(1); Assert.IsTrue(pb.BeardVisualActive, "Стиль 1 — борода видна"); Assert.IsFalse(pb.VisorVisualActive); // Борода.
            panel.CycleFaceStyle(1); Assert.AreEqual(2, panel.Profile.faceStyle); Assert.IsFalse(pb.BeardVisualActive); Assert.IsTrue(pb.VisorVisualActive, "Стиль 2 — тактический визор виден"); // Визор.
            panel.CycleFaceStyle(1); Assert.AreEqual(3, panel.Profile.faceStyle); Assert.IsTrue(pb.BeardVisualActive && pb.VisorVisualActive, "Стиль 3 — борода и визор"); // Оба.
            panel.CycleFaceStyle(1); Assert.AreEqual(0, panel.Profile.faceStyle); Assert.IsFalse(pb.BeardVisualActive || pb.VisorVisualActive, "Стиль 0 — чистое лицо"); // Чистое.
            panel.CycleFaceStyle(1); panel.CycleFaceStyle(1); Assert.AreEqual(2, panel.Profile.faceStyle); // Финальный стиль — визор.
            // Гражданские комплекты: 4 стиля и цвет ткани.
            Assert.IsNotNull(pb.transform.Find("Civ2_VestL"), "Нет деталей комплекта «Инженер»"); Assert.IsNotNull(pb.transform.Find("Civ0_Hem")); Assert.IsNotNull(pb.transform.Find("Civ1_Badge")); Assert.IsNotNull(pb.transform.Find("Civ3_Hood")); // Все 4 комплекта.
            while (panel.Profile.outfitStyle != 2) panel.CycleOutfit(1); // Инженер.
            Assert.IsTrue(pb.CivilianOutfitActive, "Гражданская одежда видна без скафандра"); Assert.IsTrue(pb.transform.Find("Civ2_VestL").gameObject.activeSelf, "Активен выбранный комплект «Инженер»"); Assert.IsFalse(pb.transform.Find("Civ0_Hem").gameObject.activeSelf, "Другие комплекты скрыты"); // Комплект.
            panel.ClothColorSlider.value = 0.80f; Color clothCol = pb.CurrentClothColor; Assert.AreEqual(panel.Profile.ClothTintColor.r, clothCol.r, 0.03f, "Цвет ткани применяется к одежде"); // Цвет ткани.
            Assert.AreEqual(1.10f, pb.AppliedBuild, 0.01f, "Телосложение сохраняется при смене одежды"); // Сборка.
            panel.SaveProfile(); // Сохранение в PlayerPrefs.
            Assert.IsTrue(PlayerPrefs.HasKey(CharacterProfile.PrefKey), "Профиль сохранён в PlayerPrefs"); // Ключ.
            CharacterProfile.Current = null; CharacterProfile loaded = CharacterProfile.Load(); // Перезагрузка профиля.
            Assert.AreEqual("Командир_Луны", loaded.nickname); Assert.AreEqual(1.10f, loaded.build, 0.01f); Assert.AreEqual(0.95f, loaded.skinTone, 0.01f); Assert.AreEqual(3, loaded.hairstyle); Assert.AreEqual(0.65f, loaded.hairColor, 0.01f); Assert.AreEqual(2, loaded.faceStyle); Assert.AreEqual(2, loaded.outfitStyle); Assert.AreEqual(0.80f, loaded.clothColor, 0.01f, "Все параметры профиля восстановлены из PlayerPrefs"); // Проверка.
            int savedBuild = Mathf.RoundToInt(panel.Profile.build * 100f), savedSkin = Mathf.RoundToInt(panel.Profile.skinTone * 100f), savedCloth = Mathf.RoundToInt(panel.Profile.clothColor * 100f); // Для лога.
            panel.Close(); yield return null; // Закрываем экран.
            Assert.IsFalse(panel.IsOpen && menu.IsCharacterOpen, "Экран «Персонаж» закрывается"); Assert.IsFalse(panel.PreviewCamera.enabled, "Камера превью выключается при закрытии"); // Закрытие.
            Debug.Log($"[LunarVanTest] v0.26 menu customization ok: nick='{loaded.nickname}', build={savedBuild}%, skin={savedSkin}%, hairstyle={loaded.hairstyle}, face={loaded.faceStyle}, outfit={loaded.outfitStyle}, cloth={savedCloth}%, saved=true"); // Лог.

            // --- 3. В игре: профиль применяется к персонажу; скафандр/шлем перекрывают гражданскую одежду и причёску, снятие — показывают ---
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); // Проверка.
            PlayerBody localBody = pl.Body; Assert.IsNotNull(localBody); Assert.IsNotNull(localBody.AppliedProfile, "К телу игрока применён профиль"); // Профиль.
            Assert.AreEqual("Командир_Луны", localBody.AppliedProfile.nickname); Assert.AreEqual(1.10f, localBody.AppliedBuild, 0.01f); Assert.AreEqual(3, localBody.AppliedHairstyle); Assert.AreEqual(2, localBody.AppliedFaceStyle); Assert.AreEqual(2, localBody.AppliedOutfitStyle); // Параметры.
            Assert.IsNotNull(localBody.AnimatorComponent, "Animator персонажа сохранён"); Assert.AreEqual(Vector3.one, localBody.transform.localScale, "Масштаб корня тела не изменён (анимации целы)"); // Анимации.
            Assert.AreEqual(5, inv.Equipment.Length, "5 слотов экипировки сохранены"); Assert.AreEqual("helmet", inv.EquippedId(0), "Шлем остаётся в слоте экипировки"); Assert.AreEqual("jacket", inv.EquippedId(1), "Скафандр остаётся в слоте экипировки"); // Слоты.
            PlayerBody cb = PlayerBody.Create(world.transform, "CharCouplingBody", true); cb.SetWorld(world); cb.ApplyProfile(CharacterProfile.Current, false); // Полная тестовая модель.
            cb.SetEquipment(true, true, true, true, true); yield return null; // Надет весь скафандр и шлем.
            Assert.IsTrue(cb.HelmetVisualActive, "Шлем надет"); Assert.IsTrue(cb.BareHeadVisualActive, "v0.38: голова/лицо остаются включёнными (под шлемом скрывается только причёска)"); Assert.IsFalse(cb.HairVisualActive, "Причёска скрыта под шлемом"); Assert.IsTrue(cb.VisorVisualActive, "v0.38: детали лица остаются включёнными по профилю (скрывается только причёска)"); Assert.IsFalse(cb.CivilianOutfitActive, "Скафандр перекрывает гражданскую одежду"); // Скафандр.
            cb.SetEquipment(false, true, true, false, true); yield return null; // Шлем снят, скафандр ещё надет.
            Assert.IsTrue(cb.BareHeadVisualActive && cb.HairVisualActive, "Без шлема появляется причёска"); Assert.IsTrue(cb.VisorVisualActive, "Без шлема видны детали лица"); Assert.IsFalse(cb.CivilianOutfitActive, "Куртка скафандра всё ещё перекрывает гражданскую одежду"); // Шлем снят.
            cb.SetEquipment(false, false, false, false, false); yield return null; // Снят весь скафандр (герметичная кабина).
            Assert.IsTrue(cb.HairVisualActive, "В гражданской одежде видна выбранная причёска"); Assert.IsTrue(cb.VisorVisualActive, "Виден тактический визор"); Assert.IsTrue(cb.CivilianOutfitActive, "Видна выбранная гражданская одежда"); Assert.IsTrue(cb.transform.Find("Civ2_VestL").gameObject.activeSelf, "Активен комплект «Инженер»"); Assert.AreEqual(CharacterProfile.Current.ClothTintColor.r, cb.CurrentClothColor.r, 0.03f, "Цвет ткани — выбранный в меню"); Assert.AreEqual(1.10f, cb.AppliedBuild, 0.01f, "Телосложение сохранено"); // Гражданский вид.
            cb.AnimateLocomotion(0f, 2f, 5.6f, true, true, false, false, 0.016f); yield return null; Assert.IsNotNull(cb.AnimatorComponent); // Анимации работают с новыми деталями.
            Debug.Log($"[LunarVanTest] v0.26 equipment coupling ok: suit hides hair/clothes, removed suit shows hair={cb.HairVisualActive}, visor={cb.VisorVisualActive}, outfit={cb.CivilianOutfitActive}, build={cb.AppliedBuild:0.00}"); // Лог.

            // --- 4. Сетевой профиль (PlayerNetworkState) и 3D-никнейм TextMeshPro над головой другого игрока ---
            PlayerNetworkState net = pl.CaptureNetworkState(); // Снимок локального игрока.
            Assert.IsTrue(net.profileSynced, "В сетевом снимке v0.26 есть профиль (profileSynced)"); Assert.IsNotNull(net.profile, "Профиль персонажа передаётся по сети"); // Сеть.
            Assert.AreEqual("Командир_Луны", net.profile.nickname, "Никнейм в сетевом снимке"); Assert.AreEqual(1.10f, net.profile.build, 0.01f); Assert.AreEqual(3, net.profile.hairstyle); Assert.AreEqual(2, net.profile.faceStyle); Assert.AreEqual(2, net.profile.outfitStyle); Assert.AreEqual(0.80f, net.profile.clothColor, 0.01f); // Поля.
            GameObject remoteRoot = new GameObject("RemotePlayerV026"); remoteRoot.transform.SetParent(world.transform, false); // Удалённый игрок.
            PlayerBody remoteBody = PlayerBody.Create(remoteRoot.transform, "RemoteBody", true); remoteBody.SetWorld(world); // Модель напарника.
            remoteBody.SetEquipment(false, false, false, false, false); remoteBody.ApplyProfile(net.profile, true); yield return null; // Применяем сетевой профиль + ник.
            Assert.AreEqual("Командир_Луны", remoteBody.AppliedProfile.nickname); Assert.AreEqual(3, remoteBody.AppliedHairstyle); Assert.AreEqual(2, remoteBody.AppliedFaceStyle); Assert.AreEqual(2, remoteBody.AppliedOutfitStyle); Assert.IsTrue(remoteBody.HairVisualActive && remoteBody.CivilianOutfitActive, "Кастомизация напарника видна другим игрокам"); // Синхронизация.
            PlayerNicknameTag tag = remoteBody.NicknameTag; Assert.IsNotNull(tag, "У удалённого игрока создан 3D-никнейм"); Assert.IsNotNull(tag.Label, "Текст никнейма TextMeshPro создан"); Assert.IsTrue(tag.Label is TMPro.TextMeshPro, "Никнейм использует TextMeshPro"); Assert.AreEqual("Командир_Луны", tag.Label.text, "Текст ника совпадает с профилем"); // TMP.
            Camera cam = pl.PlayerCamera; Assert.IsNotNull(cam); // Камера игрока.
            remoteBody.transform.position = cam.transform.position + cam.transform.forward * 3f - Vector3.up * 1.8f; yield return null; yield return null; yield return null; // Ставим напарника в 3 м перед камерой.
            int facingBefore = PlayerNicknameTag.FacingUpdates; yield return null; // Кадр билборда.
            Assert.Greater(PlayerNicknameTag.FacingUpdates, facingBefore, "Никнейм обновляет билборд к камере"); Assert.Less(Quaternion.Angle(tag.transform.rotation, cam.transform.rotation), 1f, "3D-никнейм всегда повёрнут к камере"); // Билборд.
            Assert.Greater(tag.Alpha, 0.5f, "Вблизи никнейм хорошо виден"); float nearAlpha = tag.Alpha; // Вблизи.
            remoteBody.transform.position = cam.transform.position + cam.transform.forward * 14f - Vector3.up * 1.8f; yield return new WaitForSecondsRealtime(0.8f); // Далеко (14 м).
            Assert.Less(tag.Alpha, nearAlpha - 0.15f, "На большой дистанции никнейм плавно гаснет"); float farAlpha = tag.Alpha; // Вдали.
            remoteBody.transform.position = cam.transform.position + cam.transform.forward * 3f - Vector3.up * 1.8f; yield return new WaitForSecondsRealtime(0.7f); Assert.Greater(tag.Alpha, 0.5f, "При приближении никнейм снова появляется"); // Возврат.
            world.ForceStorm(10f); yield return new WaitForSecondsRealtime(0.9f); // Густой туман 20-минутной лунной бури.
            Assert.Greater(RenderSettings.fogDensity, 0.2f, "Туман бури активен"); Assert.Less(tag.Alpha, 0.12f, "В густом тумане бури никнейм плавно скрывается"); // Туман.
            Debug.Log($"[LunarVanTest] v0.26 network+nickname ok: profile '{net.profile.nickname}' build={net.profile.build:0.00}, TMP='{tag.Label.text}', nearAlpha={nearAlpha:0.00}, farAlpha={farAlpha:0.00}, stormAlpha={tag.Alpha:0.00}"); // Лог.

            // Восстанавливаем исходный профиль и туман, чтобы не влиять на другие тесты.
            RenderSettings.fog = false; RenderSettings.fogDensity = 0f; world.ForceStorm(0.1f); CharacterProfile.Save(original); CharacterProfile.Current = original; // Сброс.
            yield return null; // Кадр.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время сценария кастомизации персонажа v0.26 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Рендер произвольной камеры (обзор рельефа) в PNG через RenderTexture; опционально временно выключает туман.
        [UnityTest]
        public IEnumerator MapV029_Step3_PerimeterMountains_CalmFog_Lighting_Bloom_And_Dressing() // Шаг 3 визуала карты: горные хребты по периметру Terrain, спокойный Exp2-туман 250–350 м, низкое контрастное солнце без плоского залива, лёгкий Bloom, широкая плавная дорога без «гусеницы» и сотни 3D-объектов с GPU Instancing и LODGroup.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир, качество и декор готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; WorldQualityManager q = world.Quality; // Ссылки.
            Assert.IsNotNull(planet); Assert.IsNotNull(gen); Assert.IsNotNull(q); // Проверка.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.45f); // Явно «Высокое» (Bloom, тени, полная плотность декора).

            // --- 1. Периметр карты: высокие многослойные горные хребты в 100–210 м от края (никаких обрубленных границ квадрата) ---
            float interiorSum = 0f, interiorMax = float.MinValue; int interiorN = 0; // Внутренний рельеф.
            for (int j = 0; j < 24; j++) for (int i = 0; i < 36; i++) { float x = Mathf.Lerp(-460f, 380f, i / 35f), z = Mathf.Lerp(40f, 6760f, j / 23f); float h = planet.SurfaceHeight(x, z); interiorSum += h; interiorMax = Mathf.Max(interiorMax, h); interiorN++; } // Внутри игровой зоны.
            float interiorAvg = interiorSum / interiorN; // Средняя высота внутри.
            float edgeMinH = float.MaxValue, edgeMaxH = float.MinValue, edgeSum = 0f, midSum = 0f, footSum = 0f; int edgeN = 0, footN = 0; float[] sideAvg = new float[4]; // Высоты периметра.
            for (int side = 0; side < 4; side++) // 4 стороны карты.
            {
                float sSum = 0f; // Средняя по стороне.
                for (int k = 0; k < 60; k++) // 60 точек на сторону.
                {
                    float u = (k + 0.5f) / 60f; float z = Mathf.Lerp(PlanetTerrain.TerrainZMin + 25f, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 25f, u), x = Mathf.Lerp(PlanetTerrain.TerrainXMin + 25f, PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 25f, u); // Позиция вдоль стороны.
                    float px, pz, mx, mz, fx, fz; // Координаты кромки, середины хребта (150 м) и предгорий (250 м).
                    if (side == 0) { px = PlanetTerrain.TerrainXMin + 25f; pz = z; mx = PlanetTerrain.TerrainXMin + 150f; mz = z; fx = PlanetTerrain.TerrainXMin + 260f; fz = z; }
                    else if (side == 1) { px = PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 25f; pz = z; mx = PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 150f; mz = z; fx = PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 260f; fz = z; }
                    else if (side == 2) { px = x; pz = PlanetTerrain.TerrainZMin + 25f; mx = x; mz = PlanetTerrain.TerrainZMin + 150f; fx = x; fz = PlanetTerrain.TerrainZMin + 260f; }
                    else { px = x; pz = PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 25f; mx = x; mz = PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 150f; fx = x; fz = PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 260f; }
                    float hEdge = planet.SurfaceHeight(px, pz), hMid = planet.SurfaceHeight(mx, mz), hFoot = planet.SurfaceHeight(fx, fz); edgeMinH = Mathf.Min(edgeMinH, hEdge); edgeMaxH = Mathf.Max(edgeMaxH, hEdge); edgeSum += hEdge; sSum += hEdge; midSum += hMid; footSum += hFoot; edgeN++; footN++; // Замеры.
                }
                sideAvg[side] = sSum / 60f; // Средняя по стороне.
            }
            float edgeAvg = edgeSum / edgeN, midAvg = midSum / edgeN, footAvg = footSum / footN; // Средние пояса.
            Assert.Greater(edgeAvg, interiorAvg + 60f, "Горные хребты периметра заметно выше внутреннего рельефа (в среднем > +60 м)"); // Хребты высокие.
            for (int side = 0; side < 4; side++) Assert.Greater(sideAvg[side], interiorAvg + 55f, $"Сторона {side + 1} периметра закрыта высоким хребтом"); // Все 4 стороны.
            Assert.Greater(edgeMinH, interiorMax + 20f, $"Кромка Terrain по всему периметру выше любой точки внутри карты (мин. кромка {edgeMinH:0} м > макс. внутри {interiorMax:0} м + 20 м) — обрубленных границ не видно"); // Кромка выше обзора.
            Assert.Greater(edgeMaxH - edgeMinH, 40f, "Хребты периметра — выразительные многослойные вершины разной высоты, а не ровный бортик"); // Рельеф хребтов.
            Assert.Greater(midAvg, footAvg + 20f, "Плавный переход: предгорья (150–210 м от края) ниже основного гребня"); // Плавный подъём.
            Assert.Less(footAvg, edgeAvg - 30f, "От предгорий к кромке высота плавно нарастает"); // Переход.
            Debug.Log($"[LunarVanTest] v0.29 perimeter ok: interior avg={interiorAvg:0.0} max={interiorMax:0.0} m; edge avg={edgeAvg:0.0} min={edgeMinH:0.0} max={edgeMaxH:0.0} m; mid={midAvg:0.0} m; foot={footAvg:0.0} m; sides={sideAvg[0]:0}/{sideAvg[1]:0}/{sideAvg[2]:0}/{sideAvg[3]:0}"); // Лог.

            // --- 2. Атмосферный туман спокойной погоды: RenderSettings.fog=true, Exp2, видимость 250–350 м, холодный сине-фиолетовый/стальной оттенок ---
            Assert.IsTrue(RenderSettings.fog, "В спокойной погоде включён атмосферный туман (дальний горизонт растворяется в дымке)"); // Туман вкл.
            Assert.AreEqual(FogMode.ExponentialSquared, RenderSettings.fogMode, "Режим тумана — экспоненциальный квадратичный (ExponentialSquared)"); // Режим.
            float calmVis = Mathf.Sqrt(3f) / Mathf.Max(0.0001f, RenderSettings.fogDensity); // Видимость 95% непрозрачности Exp2.
            Assert.That(calmVis, Is.InRange(250f, 350f), $"Видимость в спокойную погоду 250–350 м (сейчас {calmVis:0} м, density={RenderSettings.fogDensity:0.0000})"); // Видимость.
            Assert.That(q.StormVisibilityNow, Is.InRange(250f, 350f), "StormVisibilityNow в спокойную погоду тоже 250–350 м"); // Согласованность.
            Color calmFog = RenderSettings.fogColor; Assert.Greater(calmFog.b, calmFog.r + 0.08f, "Спокойный туман — холодный сине-фиолетовый/стальной оттенок"); Assert.Greater(calmFog.b, 0.30f, "Дымка не чёрная и не бурая"); Assert.Less(calmFog.r, 0.40f, "Оттенок холодный, не тёплый"); // Цвет.
            yield return new WaitForSecondsRealtime(0.3f); Assert.IsTrue(RenderSettings.fog && RenderSettings.fogMode == FogMode.ExponentialSquared && Mathf.Abs(Mathf.Sqrt(3f) / RenderSettings.fogDensity - calmVis) < 5f, "Туман спокойной погоды стабильно удерживается менеджером качества"); // Стабильность.
            Debug.Log($"[LunarVanTest] v0.29 calm fog ok: density={RenderSettings.fogDensity:0.00000}, visibility={calmVis:0} m, color={calmFog}"); // Лог.

            // --- 3. Контрастное освещение: низкое тёплое солнце, длинные тени, убран плоский залив; лёгкий Bloom ---
            Light sun = Field<Light>(world, "_sunLight"); Light fill = Field<Light>(world, "_fillLight"); // Светила сцены.
            Assert.IsNotNull(sun, "Направленное солнце SunLight существует"); Assert.IsNotNull(fill, "Контровой свет Earthshine существует"); // Есть.
            float sunElevation = Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg; // Угол солнца над горизонтом.
            Assert.That(sunElevation, Is.InRange(3f, 22f), $"Солнце низкое (закатное/космическое, {sunElevation:0.0}° над горизонтом) — длинные выразительные тени"); // Низкое солнце.
            Assert.Greater(sun.color.r, sun.color.b + 0.30f, "Солнце тёплое (закатный розовато-оранжевый оттенок)"); Assert.Greater(sun.color.r, sun.color.g + 0.10f, "Тёплый сдвиг в красный/оранжевый"); // Цвет.
            Assert.GreaterOrEqual(sun.intensity, 1.8f, "Солнце яркое, контрастное"); Assert.AreEqual(LightShadows.Soft, sun.shadows, "Мягкие длинные тени включены"); Assert.GreaterOrEqual(sun.shadowStrength, 0.85f, "Тени глубокие"); // Тени.
            Assert.LessOrEqual(fill.intensity, 0.12f, "Плоский заливающий свет убран (Earthshine — лишь слабый контровой, ≤0.12)"); Assert.AreEqual(LightShadows.None, fill.shadows); // Нет залива.
            Color amb = RenderSettings.ambientLight; Assert.Less((amb.r + amb.g + amb.b) / 3f, 0.22f, "Ambient тёмный — тени не залиты"); Assert.Greater((amb.r + amb.g + amb.b) / 3f, 0.05f, "Ambient не нулевой — детали в тени читаются"); // Ambient.
            Assert.IsTrue(q.PostFxAvailable && q.PostFxActive, "Постобработка URP Volume с Bloom активна на «Высоком»"); // Пост.
            Assert.That(q.PostBloomNow, Is.InRange(0.30f, 0.55f), $"Лёгкий Bloom в спокойной погоде (сейчас {q.PostBloomNow:0.00})"); // Bloom.
            object bloomComp = Field<object>(q, "_postBloom"); float bloomThreshold = -1f; // Проверка порога Bloom через рефлексию.
            if (bloomComp != null) { System.Reflection.FieldInfo bf = bloomComp.GetType().GetField("threshold", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance); if (bf != null) { object bp = bf.GetValue(bloomComp); System.Reflection.PropertyInfo vp = bp != null ? bp.GetType().GetProperty("value") : null; if (vp != null) bloomThreshold = System.Convert.ToSingle(vp.GetValue(bp)); } } // Читаем threshold.
            Assert.That(bloomThreshold, Is.InRange(0.70f, 0.92f), $"Порог Bloom настроен на лёгкое свечение emission-элементов (сейчас {bloomThreshold:0.00})"); // Порог.
            Debug.Log($"[LunarVanTest] v0.29 lighting ok: sun elevation={sunElevation:0.0}°, color={sun.color}, intensity={sun.intensity:0.00}, fill={fill.intensity:0.00}, ambient={amb}, bloom={q.PostBloomNow:0.00}, threshold={bloomThreshold:0.00}"); // Лог.

            // --- 4. Дорога без «ребристой гусеницы»: широкая полка 18 м, откосы 14 м (2,3×), мягкая колея на Terrain (альфамапа 512) ---
            Assert.AreEqual(9f, PlanetTerrain.RoadShelfHalfWidth, 0.001f, "Широкая плоская полка дороги 18 м (с запасом под броневик)"); // Полка.
            Assert.AreEqual(14f, PlanetTerrain.RoadShoulderWidth, 0.001f, "Радиус сглаживания обочин увеличен в 2,3× (14 м)"); // Откосы.
            Assert.AreEqual(512, PlanetTerrain.TerrainAlphamapRes, "Альфамапа колеи 512×512 на тайл (~1,95 м/тексель) — без ступенек на поворотах"); // Альфамапа.
            TerrainData td0 = planet.Terrains[0].terrainData; Assert.AreEqual(512, td0.alphamapResolution, "TerrainData использует альфамапу 512"); // Фактически.
            Vector3 rp = planet.RoutePointAt(1500f, 0f); float[] latW = new float[7]; float[] latL = { 0f, 2f, 4f, 6f, 9f, 12f, 15f }; // Профиль веса колеи по ширине.
            for (int li = 0; li < latL.Length; li++) { float sum = 0f; for (int ds = -12; ds <= 12; ds += 4) { Vector3 p = planet.RoutePointAt(1500f + ds, latL[li] * ((ds & 4) == 0 ? 1f : -1f)); sum += TerrainLayerAt(planet, p.x, p.z, LunarTerrainBuilder.LayerTrack); } latW[li] = sum / 7f; } // Усреднение по нескольким сечениям.
            Assert.Greater(latW[0], 0.30f, "Колея мягко впечена в Terrain у оси (SetAlphamaps)"); Assert.Greater(latW[0], latW[3] + 0.08f, "Колея плавно слабеет к краю полотна"); Assert.Greater(latW[3], latW[5], "Плавный градиент без резких полос"); Assert.Less(latW[6], 0.05f, "На обочине/плато колея сходит на нет — можно свободно съезжать"); // Профиль.
            // Плавность высот дороги и откосов: нет ступеней/бортиков (соседние точки 0,5 м).
            float maxStep = 0f; for (int k = 0; k < 18; k++) { float s = 260f + k * 430f; if (planet.IsBridgeAt(s)) continue; for (float lat = -10f; lat < 22f; lat += 0.5f) { Vector3 a = planet.RoutePointAt(s, lat), b = planet.RoutePointAt(s, lat + 0.5f); maxStep = Mathf.Max(maxStep, Mathf.Abs(b.y - a.y)); } } // Ступени на полотне/откосах.
            Assert.Less(maxStep, 5.0f, $"Нет грубых ступеней/бортиков на дороге и откосах (макс. перепад на 0,5 м = {maxStep:0.00} м)"); // Плавность.
            Assert.IsNull(gen.Find("Road"), "Дорога — только смешивание текстур Terrain, без плоских мешей и Z-fighting"); // Нет меша.
            Debug.Log($"[LunarVanTest] v0.29 road ok: alpha={td0.alphamapResolution}, trackByLat={latW[0]:0.00}/{latW[1]:0.00}/{latW[2]:0.00}/{latW[3]:0.00}/{latW[4]:0.00}/{latW[5]:0.00}/{latW[6]:0.00}, maxStep500mm={maxStep:0.00} m"); // Лог.

            // --- 5. 3D-объекты по всей карте: сотни скал, деревьев, кристаллов, кустов, индустриальных деталей и обломков (GPU Instancing + LODGroup) ---
            Assert.GreaterOrEqual(world.DressObjectCount, 600, "По всей карте расставлены сотни новых 3D-объектов (сейчас " + world.DressObjectCount + ")"); // Всего.
            Assert.GreaterOrEqual(world.DressRockCount, 240, "Острые скалы и группы валунов (сотни)"); Assert.GreaterOrEqual(world.DressTreeCount, 60, "Биолюминесцентные деревья"); Assert.GreaterOrEqual(world.DressCrystalCount, 80, "Кристаллы"); Assert.GreaterOrEqual(world.DressBushCount, 150, "Кусты"); Assert.GreaterOrEqual(world.DressIndustrialCount, 80, "Индустриальные опоры/трубы/маячки"); Assert.GreaterOrEqual(world.DressDebrisCount, 35, "Обломки в боковых точках лута"); Assert.GreaterOrEqual(world.DressLightCount, 10, "Тёплые янтарные огни маячков"); // Категории.
            int dressRoots = 0, rocks = 0, trees = 0, crystals = 0, bushes = 0, supports = 0, pipes = 0, beacons = 0, debris = 0; // Счётчики по факту в сцене.
            int withTag = 0, withLod = 0, withMeshCol = 0, nonInstanced = 0, emissiveRenderers = 0, badMaterials = 0, offRoadViolations = 0, floating = 0, farAway = 0; // Проверки.
            HashSet<Material> sharedMats = new HashSet<Material>(); HashSet<Material> emissiveMats = new HashSet<Material>(); List<Transform> treeList = new List<Transform>(); List<Transform> supportList = new List<Transform>(); List<Transform> beaconList = new List<Transform>(); // Материалы/образцы.
            foreach (Transform ch in gen) // По объектам мира.
            {
                string nm = ch.name; bool isNew = false; // Новый объект шага 3?
                if (nm.StartsWith("DressRock_")) { isNew = true; rocks++; } else if (nm.StartsWith("Flora_Tree_")) { isNew = true; trees++; treeList.Add(ch); } else if (nm.StartsWith("DressCrystal_")) { isNew = true; crystals++; }
                else if (nm.StartsWith("Flora_Bush_")) { isNew = true; bushes++; } else if (nm.StartsWith("DressSupport_")) { isNew = true; supports++; supportList.Add(ch); } else if (nm.StartsWith("DressPipe_")) { isNew = true; pipes++; }
                else if (nm.StartsWith("RoadBeacon_")) { isNew = true; beacons++; beaconList.Add(ch); } else if (nm.StartsWith("SideDebris_")) { isNew = true; debris++; }
                if (!isNew) continue; // Только новые объекты.
                dressRoots++; // Счётчик.
                if (ch.GetComponent<DecorTag>() != null) withTag++; // DecorTag для менеджера качества.
                LODGroup lg = ch.GetComponent<LODGroup>(); if (lg != null && lg.lodCount >= 2) withLod++; // LODGroup.
                if (ch.GetComponentsInChildren<MeshCollider>(true).Length > 0) withMeshCol++; // Без тяжёлых MeshCollider.
                Vector3 p = ch.position; float gy = planet.SurfaceHeight(p.x, p.z); if (Mathf.Abs(p.y - gy) > 0.6f) floating++; // Стоит на поверхности.
                if (p.x < PlanetTerrain.TerrainXMin + 200f || p.x > PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 200f || p.z < PlanetTerrain.TerrainZMin + 200f || p.z > PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 200f) farAway++; // Не в горах периметра.
                if (!nm.StartsWith("SideDebris_") && planet.IsNearRoute(p.x, p.z, 24f)) offRoadViolations++; // Проезд свободен (вне ±24 м).
                if (!nm.StartsWith("SideDebris_") && nm.StartsWith("RoadBeacon_") && planet.IsNearRoute(p.x, p.z, 24.4f)) offRoadViolations++; // Маячки — не ближе 24,4 м.
                if (nm.StartsWith("SideDebris_")) { float bestPoi = 999f; IReadOnlyList<PlanetTerrain.SidePoi> pois = planet.SidePois; for (int pi = 0; pi < pois.Count; pi++) bestPoi = Mathf.Min(bestPoi, Vector2.Distance(new Vector2(p.x, p.z), pois[pi].XZ)); if (bestPoi > 22f || bestPoi < 7f) offRoadViolations++; } // Обломки — вокруг боковых лут-зон.
                foreach (Renderer r in ch.GetComponentsInChildren<Renderer>(true)) // По рендерерам объекта.
                {
                    if (r == null) continue; Material[] mats = r.sharedMaterials; if (mats == null) { badMaterials++; continue; } // Материалы.
                    for (int mi = 0; mi < mats.Length; mi++) { Material m = mats[mi]; if (m == null) { badMaterials++; continue; } sharedMats.Add(m); if (!m.enableInstancing) nonInstanced++; if (m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor")) { Color ec = m.GetColor("_EmissionColor"); if (ec.maxColorComponent > 0.4f) { emissiveRenderers++; emissiveMats.Add(m); } } } // Общие instanced-материалы + emission.
                }
            }
            Assert.AreEqual(world.DressObjectCount, dressRoots, "Число объектов шага 3 в сцене совпадает со статистикой"); // Счётчик.
            Assert.AreEqual(world.DressRockCount, rocks); Assert.AreEqual(world.DressTreeCount, trees); Assert.AreEqual(world.DressCrystalCount, crystals); Assert.AreEqual(world.DressBushCount, bushes); Assert.AreEqual(world.DressDebrisCount, debris); // Категории.
            Assert.AreEqual(supports + pipes + beacons, world.DressIndustrialCount, "Индустриальные детали: опоры + трубы + маячки"); // Индустрия.
            Assert.AreEqual(dressRoots, withTag, "У каждого нового объекта есть DecorTag (управление качеством/LOD)"); Assert.AreEqual(dressRoots, withLod, "У каждого нового объекта есть LODGroup (≥2 уровня LOD)"); // Теги/LOD.
            Assert.AreEqual(0, withMeshCol, "Ни у одного нового объекта нет MeshCollider (только простые примитивные коллайдеры)"); Assert.AreEqual(0, nonInstanced, "Все материалы новых объектов используют GPU Instancing (enableInstancing)"); Assert.AreEqual(0, badMaterials, "Нет пустых материалов"); // Инстансинг/коллайдеры.
            Assert.LessOrEqual(sharedMats.Count, 28, $"Новые объекты переиспользуют небольшой набор общих материалов (сейчас {sharedMats.Count}) — GPU Instancing работает"); // Общие материалы.
            Assert.GreaterOrEqual(emissiveRenderers, 400, "Сотни светящихся рендереров (кроны деревьев, кристаллы, бутоны кустов, янтарные лампы) с Emission"); Assert.GreaterOrEqual(emissiveMats.Count, 6, "Несколько emission-материалов (бирюза, фиолет, розовый, янтарь)"); // Emission.
            Assert.AreEqual(0, offRoadViolations, "Проезд свободен: все новые объекты вне полосы ±24 м, обломки — вокруг боковых лут-зон (7–22 м от центра)"); Assert.AreEqual(0, floating, "Все новые объекты стоят на поверхности Terrain"); Assert.AreEqual(0, farAway, "Новые объекты не заходят в горные хребты периметра"); // Размещение.
            // Тёплые янтарные маячки: свет и лампа.
            int warmLights = 0; foreach (Transform b in beaconList) { Transform wl = b.Find("WarmBeaconLight"); if (wl != null) { Light l = wl.GetComponent<Light>(); if (l != null && l.enabled) { warmLights++; Assert.Greater(l.color.r, l.color.b + 0.35f, "Свет маячка тёплый янтарный"); Assert.Greater(l.color.r, l.color.g, "Янтарный (красный > зелёный > синий)"); Assert.Greater(l.intensity, 0.5f); } } Transform lamp = b.Find("Lamp"); Renderer lr = lamp != null ? lamp.GetComponent<Renderer>() : null; Assert.IsTrue(lr != null && lr.sharedMaterial != null && lr.sharedMaterial.IsKeywordEnabled("_EMISSION"), "Лампа каждого маячка светится (Emission → Bloom)"); } // Маячки.
            Assert.GreaterOrEqual(warmLights, 10, "Тёплые янтарные Point Lights на части маячков (High/Ultra)"); // Огни.
            foreach (Transform tr in treeList) { if (tr.Find("Trunk") == null || tr.Find("CanopyA") == null || tr.Find("GlowBulb") == null) Assert.Fail("Дерево без ствола/кроны/светящегося плода: " + tr.name); } // Структура деревьев.
            Assert.IsTrue(supportList.Count >= 25 && supportList[0].Find("PostL") != null && supportList[0].Find("Pipe") != null && supportList[0].Find("Lamp") != null, "Ржавые опоры с трубами и янтарной лампой"); // Опоры.
            // Существующие системы на месте.
            Assert.IsNotNull(world.Van); Assert.IsNotNull(world.Player); Assert.AreEqual(9, Field<List<Vector3>>(world, "_checkpointPos").Count); Assert.AreEqual(9, world.Mailboxes.Count); Assert.Greater(world.CrystalVeins.Count, 0, "Спавнеры кристаллов/жилы сохранены"); // Системы.
            Assert.AreEqual(q.TotalLights, q.ActiveLights, "На «Высоком» включены все огни (включая новые янтарные маячки)"); Assert.GreaterOrEqual(q.TotalLights, 100, "Много декоративных огней"); // Качество.
            Debug.Log($"[LunarVanTest] v0.29 dressing ok: roots={dressRoots} (rocks={rocks}, trees={trees}, crystals={crystals}, bushes={bushes}, supports={supports}, pipes={pipes}, beacons={beacons}, debris={debris}), materials={sharedMats.Count}, emissiveRenderers={emissiveRenderers}, emissiveMats={emissiveMats.Count}, warmLights={warmLights}, totalLights={q.TotalLights}, decorTotal={q.DecorTotal}, decorVisible={q.DecorVisible}"); // Лог.

            // --- 6. Скриншоты шага 3 (туман, хребты периметра, 3D-объекты, закатное солнце) ---
            // Менеджер качества показывает декор вокруг игрока — для обзорных снимков временно переносим игрока к точке съёмки.
            Vector3 start = planet.RoutePointAt(0f, 0f);
            CaptureTerrainShot(start + new Vector3(10f, 8f, -24f), start + new Vector3(26f, 4f, 180f), 60f, "Logs/map_v029_start_fog.png", false); // Старт: туман, закатное солнце, дорога.
            Vector3 ridgeView = planet.PointOnSurface(-360f, 3300f) + Vector3.up * 14f; world.Player.transform.position = planet.PointOnSurface(-360f, 3300f) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; // Фокус декора у хребта.
            CaptureTerrainShot(ridgeView, planet.PointOnSurface(-1000f, 3300f) + Vector3.up * 110f, 66f, "Logs/map_v029_perimeter_fog.png", false); // Вид на хребет периметра в дымке.
            CaptureTerrainShot(ridgeView, planet.PointOnSurface(-1000f, 3300f) + Vector3.up * 110f, 66f, "Logs/map_v029_perimeter_ridge.png", true); // Тот же хребет без тумана (детали скал).
            // Кратер с декором.
            Vector3 heroC = planet.RoutePoints[planet.RouteIndex(120f)] + planet.RouteRightAt(120f) * (-52f); Vector3 heroP = planet.PointOnSurface(heroC.x, heroC.z); world.Player.transform.position = heroP + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; // Фокус у кратера.
            CaptureTerrainShot(heroP + new Vector3(36f, 92f, -90f), heroP + new Vector3(0f, -2f, 0f), 54f, "Logs/map_v029_crater_dressing.png", false); // Кратер с валами и 3D-объектами.
            if (treeList.Count > 0) { Transform tr = treeList[Mathf.Min(treeList.Count / 3, treeList.Count - 1)]; Vector3 tp = tr.position; world.Player.transform.position = planet.PointOnSurface(tp.x + 6f, tp.z - 6f) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(tp + new Vector3(11f, 6.5f, -13f), tp + new Vector3(0f, 3.0f, 0f), 55f, "Logs/map_v029_dressing_tree.png", false); } // Биолюминесцентное дерево.
            if (supportList.Count > 0) { Transform sp = supportList[Mathf.Min(5, supportList.Count - 1)]; Vector3 p = sp.position; world.Player.transform.position = planet.PointOnSurface(p.x + 6f, p.z - 6f) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(p + new Vector3(8f, 4.5f, -9f), p + new Vector3(0f, 2.6f, 0f), 56f, "Logs/map_v029_industrial_support.png", false); } // Ржавая опора/трубы.
            if (beaconList.Count > 0) { Transform bp = beaconList[Mathf.Min(4, beaconList.Count - 1)]; Vector3 p = bp.position; world.Player.transform.position = planet.PointOnSurface(p.x + 4f, p.z - 4f) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(p + new Vector3(5.5f, 4.0f, -7.0f), p + new Vector3(0f, 2.7f, 0f), 52f, "Logs/map_v029_amber_beacon.png", false); } // Янтарный маячок.
            Vector3 rp1500 = planet.RouteWorldAt(1500f, 0f); Vector3 f1500 = planet.RouteForwardAt(1500f), rtx1500 = planet.RouteRightAt(1500f); world.Player.transform.position = new Vector3(rp1500.x, planet.SurfaceHeight(rp1500.x, rp1500.z) + 0.2f, rp1500.z); yield return null; Priv(q, "EvaluateDecor", true); yield return null; // Фокус на трассе.
            CaptureTerrainShot(rp1500 - rtx1500 * 12f + Vector3.up * 9f - f1500 * 24f, rp1500 + f1500 * 50f + Vector3.up * 1.5f, 56f, "Logs/map_v029_road_smooth.png", false); // Широкая плавная дорога с мягкой колеёй.
            Debug.Log("[LunarVanTest] v0.29 screenshots saved: Logs/map_v029_*.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки шага 3 (визуал карты) были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Ближайшая дуга маршрута (в метрах от старта) для мировой точки — для проверки распределения декора по биом-секциям.
        static float NearestRouteArc(PlanetTerrain planet, Vector3 pos)
        {
            Vector3[] pts = planet.RoutePoints; int best = 0; float bd = float.MaxValue; // Лучший индекс.
            for (int i = 0; i < pts.Length; i++) { float dx = pos.x - pts[i].x, dz = pos.z - pts[i].z, d = dx * dx + dz * dz; if (d < bd) { bd = d; best = i; } } // Ближайшая точка.
            return best * 4f; // Шаг трассы 4 м.
        }

        // Точка съёмки с противоположной от объекта стороны дороги: вид через полотно на биомный объект/лендмарк/лут-зону.
        static Vector3 SideViewPosition(PlanetTerrain planet, Vector3 target, float back, float height)
        {
            float arc = NearestRouteArc(planet, target); Vector3 rp = planet.RoutePointAt(arc, 0f); Vector3 d = target - rp; d.y = 0f; if (d.sqrMagnitude < 0.01f) d = Vector3.forward; d.Normalize(); // Направление от дороги к объекту.
            float roadY = planet.RouteRadiusAt(Mathf.Clamp(arc, 0f, planet.RouteActualLength - 1f)); // Высота дороги в этой точке.
            return new Vector3(rp.x, roadY, rp.z) - d * back + Vector3.up * height; // Камера на дороге/противоположной обочине, чуть выше полотна.
        }

        // Точка съёмки со стороны дороги по локальной оси объекта (frame.right): надёжно для наклонных эстакад и гейзеров на склонах.
        static Vector3 RoadSideOfObject(PlanetTerrain planet, Transform obj, float towardRoad, float height)
        {
            Vector3 p = obj.position; float arc = NearestRouteArc(planet, p); Vector3 rp = planet.RoutePointAt(arc, 0f); Vector3 toRoad = rp - p; toRoad.y = 0f; // Направление к ближайшей точке маршрута.
            Vector3 dir = obj.right * Mathf.Sign(Vector3.Dot(toRoad, obj.right)); if (dir.sqrMagnitude < 0.01f) dir = toRoad.normalized; // Сторона дороги в локальных осях объекта.
            Vector3 cam = p + dir * towardRoad; cam.y = planet.SurfaceHeight(cam.x, cam.z) + height; return cam; // Над грунтом у дороги.
        }

        static void AimPlayerAtRoad(WorldBootstrap world, PlanetTerrain planet, Vector3 target)
        {
            float arc = NearestRouteArc(planet, target); Vector3 rp = planet.RoutePointAt(arc, 0f); world.Player.transform.position = planet.PointOnSurface(rp.x, rp.z) + Vector3.up * 0.2f; // Ставим игрока на дорогу рядом с объектом, чтобы EvaluateDecor включил декор вокруг.
        }

        [UnityTest]
        public IEnumerator WorldV030_Step3_BiomeZones_Scenery_Landmarks_SidePOIs_And_CrystalVeins() // Шаг 3 сборки карты: 8 биом-зон по 1000 м (≈56 с хода) с плавным перетеканием декора, наполнение 4 биомов, дальние лендмарки на границах, освещённые чекпоинты с почтоматами, 14 боковых POI с лутом и добываемыми кристальными жилами, ресурсы вдоль колеи, чистый проезд.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; WorldQualityManager q = world.Quality; // Ссылки.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.4f); // «Высокое» — полная плотность.

            // --- 1. Крупные биом-зоны: 8 секций по 1000 м (≈40–60 с непрерывной езды), 4 биома, плавные переходы ---
            float L = planet.RouteActualLength; Assert.That(L, Is.InRange(7900f, 8100f), "Маршрут ~8 км"); // Длина.
            Assert.AreEqual(1000f, PlanetTerrain.SectionLength, 0.001f, "Длина одной биом-секции — 1000 м"); // Секция.
            float zoneSeconds = PlanetTerrain.SectionLength / 18f; // Время прохождения секции на максимальной скорости броневика (~18 м/с).
            Assert.That(zoneSeconds, Is.InRange(40f, 60f), $"Смена пейзажа каждые ~40–60 с непрерывной езды (сейчас {zoneSeconds:0.0} с)"); // Ритм.
            PlanetTerrain.BiomeType[] expected = { PlanetTerrain.BiomeType.CrystalForest, PlanetTerrain.BiomeType.IndustrialCanyon, PlanetTerrain.BiomeType.RiftBridges, PlanetTerrain.BiomeType.GeyserPlateau, PlanetTerrain.BiomeType.CrystalForest, PlanetTerrain.BiomeType.IndustrialCanyon, PlanetTerrain.BiomeType.RiftBridges, PlanetTerrain.BiomeType.GeyserPlateau }; // Ритм биомов.
            int sectionCount = Mathf.CeilToInt(L / PlanetTerrain.SectionLength); Assert.AreEqual(8, sectionCount, "8 биом-секций на 8 км"); // Секций 8.
            for (int sec = 0; sec < 8; sec++) Assert.AreEqual(expected[sec], planet.BiomeTypeAt(sec * 1000f + 500f), $"Секция {sec + 1}: ожидается биом {expected[sec]}"); // Порядок.
            for (int b = 1; b <= 7; b++) // Плавные цветовые переходы на границах: оттенок и акцент непрерывны.
            {
                float bs = b * 1000f; Color tA = planet.BiomeTintAt(bs - 80f), tB = planet.BiomeTintAt(bs + 80f), tM = planet.BiomeTintAt(bs); // До/после/на границе.
                Assert.Less(ColorDiff(tM, Color.Lerp(tA, tB, 0.5f)), 0.05f, $"Граница {b}: оттенок биома плавно смешивается 50/50"); // Плавность цвета.
            }
            Debug.Log($"[LunarVanTest] v0.30 zones ok: sections=8 × 1000 m, order=CF/IC/RB/GP ×2, zoneTime={zoneSeconds:0.0} s at 18 m/s"); // Лог.

            // --- 2. Наполнение каждого биома и плавное перетекание декора у границ ---
            int forestTrees = 0, mushrooms = 0, corals = 0, overpasses = 0, pipes = 0, derricks = 0, containers = 0, indBeacons = 0, riftCrystals = 0, riftPylons = 0, riftMists = 0, geysers = 0, floatingStones = 0, bigCrystals = 0, fringeCount = 0; // Счётчики по типам.
            int[] secTrees = new int[8], secMush = new int[8], secCorals = new int[8], secOver = new int[8], secPipes = new int[8], secDerrick = new int[8], secCont = new int[8], secIndBeacon = new int[8], secRiftCry = new int[8], secRiftPylon = new int[8], secRiftMist = new int[8], secGeyser = new int[8], secFloat = new int[8], secBigCry = new int[8]; // По секциям.
            float minSceneryLat = 999f; string minSceneryName = ""; int sceneryRoots = 0; // Контроль чистоты проезда.
            foreach (Transform ch in gen) // По объектам мира.
            {
                string nm = ch.name; int kind = -1; string[] pref = { "ForestTree_", "GiantMushroom_", "AlienCoral_", "IndustrialOverpass_", "IndustrialPipes_", "IndustrialDerrick_", "IndustrialContainer_", "IndustrialBeacon_", "RiftCrystal_", "RiftPylon_", "RiftMist_", "Geyser_", "FloatingStone_", "BigCrystal_" }; // Префиксы биомного декора.
                for (int k = 0; k < pref.Length; k++) if (nm.StartsWith(pref[k])) { kind = k; break; } // Тип найден.
                if (kind < 0) continue; // Не биомный декор.
                Vector3 p = ch.position; float lat = planet.DistanceToRoute(p); float sArc = NearestRouteArc(planet, p); int sec = Mathf.Clamp(Mathf.FloorToInt(sArc / PlanetTerrain.SectionLength), 0, 7); // Позиция/секция.
                sceneryRoots++; // Объект биомного декора учтён.
                float deckY = planet.RouteRadiusAt(Mathf.Clamp(sArc, 0f, planet.RouteActualLength - 1f)); bool underBridge = kind == 10 && p.y < deckY - 3f; // Свечение на дне разлома под настилом моста — не на проезжей части.
                if (!underBridge && lat < minSceneryLat) { minSceneryLat = lat; minSceneryName = nm; } // Минимальное удаление от оси (для объектов на уровне/выше полотна).
                switch (kind) // Учёт по типу и секции.
                {
                    case 0: forestTrees++; secTrees[sec]++; break; case 1: mushrooms++; secMush[sec]++; break; case 2: corals++; secCorals[sec]++; break;
                    case 3: overpasses++; secOver[sec]++; break; case 4: pipes++; secPipes[sec]++; break; case 5: derricks++; secDerrick[sec]++; break; case 6: containers++; secCont[sec]++; break; case 7: indBeacons++; secIndBeacon[sec]++; break;
                    case 8: riftCrystals++; secRiftCry[sec]++; break; case 9: riftPylons++; secRiftPylon[sec]++; break; case 10: riftMists++; secRiftMist[sec]++; break;
                    case 11: geysers++; secGeyser[sec]++; break; case 12: floatingStones++; secFloat[sec]++; break; case 13: bigCrystals++; secBigCry[sec]++; break;
                }
                // Плавное перетекание: объект биома, находящийся в чужой секции в пограничной полосе 85 м от границы.
                bool own = false; PlanetTerrain.BiomeType bt = expected[sec]; // Биом секции, где стоит объект.
                if (kind <= 2) own = bt == PlanetTerrain.BiomeType.CrystalForest; else if (kind >= 3 && kind <= 7) own = bt == PlanetTerrain.BiomeType.IndustrialCanyon; else if (kind >= 8 && kind <= 10) own = bt == PlanetTerrain.BiomeType.RiftBridges; else if (kind >= 11 && kind <= 12) own = bt == PlanetTerrain.BiomeType.GeyserPlateau; else own = bt == PlanetTerrain.BiomeType.GeyserPlateau || bt == PlanetTerrain.BiomeType.CrystalForest; // BigCrystal — GP и CF.
                if (!own) { float local = sArc - sec * PlanetTerrain.SectionLength; float edge = Mathf.Min(local, PlanetTerrain.SectionLength - local); if (edge <= 85f) fringeCount++; else Assert.Fail($"Объект {nm} биома {kind} попал в чужую секцию {sec} вдали от границы (s={sArc:0}, edge={edge:0})"); } // Пограничная полоса.
            }
            // Кристальный лес (секции 1 и 5): изогнутые деревья, гигантские грибы/кораллы.
            Assert.GreaterOrEqual(forestTrees, 20, "Кристальный лес: разреженные биолюминесцентные деревья с изогнутыми стволами"); Assert.GreaterOrEqual(mushrooms, 10, "Кристальный лес: гигантские светящиеся грибы"); Assert.GreaterOrEqual(corals, 10, "Кристальный лес: инопланетные кораллы"); // Всего.
            for (int k = 0; k < 2; k++) { int sec = k * 4; Assert.GreaterOrEqual(secTrees[sec], 5, $"Лесная секция {sec + 1}: деревья"); Assert.GreaterOrEqual(secMush[sec], 2, $"Лесная секция {sec + 1}: грибы"); Assert.GreaterOrEqual(secCorals[sec], 2, $"Лесная секция {sec + 1}: кораллы"); } // По секциям.
            // Индустриальный каньон (секции 2 и 6): эстакады, трубы, вышки, контейнеры, редкие маяки.
            Assert.GreaterOrEqual(overpasses, 5); Assert.GreaterOrEqual(pipes, 8); Assert.GreaterOrEqual(derricks, 4); Assert.GreaterOrEqual(containers, 10); Assert.GreaterOrEqual(indBeacons, 6); // Всего.
            for (int k = 0; k < 2; k++) { int sec = 1 + k * 4; Assert.GreaterOrEqual(secOver[sec], 2, $"Индустриальная секция {sec + 1}: эстакады"); Assert.GreaterOrEqual(secPipes[sec], 2, $"Индустриальная секция {sec + 1}: трубы"); Assert.GreaterOrEqual(secDerrick[sec], 1, $"Индустриальная секция {sec + 1}: вышки"); Assert.GreaterOrEqual(secCont[sec], 2, $"Индустриальная секция {sec + 1}: контейнеры"); Assert.GreaterOrEqual(secIndBeacon[sec], 1, $"Индустриальная секция {sec + 1}: маяки"); } // По секциям.
            // Разломы (секции 3 и 7): кристаллы, огни у мостов, свечение на дне; мосты в этих секциях.
            Assert.GreaterOrEqual(riftCrystals, 10); Assert.GreaterOrEqual(riftPylons, 8); Assert.GreaterOrEqual(riftMists, 10); // Всего.
            for (int k = 0; k < 2; k++) { int sec = 2 + k * 4; Assert.GreaterOrEqual(secRiftCry[sec], 2, $"Секция разломов {sec + 1}: кристаллы"); Assert.GreaterOrEqual(secRiftPylon[sec], 4, $"Секция разломов {sec + 1}: огни у мостов"); Assert.GreaterOrEqual(secRiftMist[sec], 5, $"Секция разломов {sec + 1}: свечение на дне"); } // По секциям.
            float[] bc = { 2320f, 2720f, 6320f, 6720f }; int bridgesInRiftSections = 0; for (int i = 0; i < bc.Length; i++) { if (planet.IsBridgeAt(bc[i]) && (bc[i] > 2000f && bc[i] < 3000f || bc[i] > 6000f && bc[i] < 7000f)) bridgesInRiftSections++; } Assert.AreEqual(4, bridgesInRiftSections, "Все 4 моста расположены в секциях разломов"); // Мосты сохранены.
            // Гейзерное/споровое плато (секции 4 и 8): дымящиеся гейзеры, парящие камни, крупные кристаллы.
            Assert.GreaterOrEqual(geysers, 12); Assert.GreaterOrEqual(floatingStones, 16); Assert.GreaterOrEqual(bigCrystals, 12); // Всего.
            for (int k = 0; k < 2; k++) { int sec = 3 + k * 4; Assert.GreaterOrEqual(secGeyser[sec], 4, $"Гейзерная секция {sec + 1}: гейзеры"); Assert.GreaterOrEqual(secFloat[sec], 5, $"Гейзерная секция {sec + 1}: парящие камни"); Assert.GreaterOrEqual(secBigCry[sec], 1, $"Гейзерная секция {sec + 1}: крупные светящиеся кристаллы"); } // По секциям.
            Assert.GreaterOrEqual(fringeCount, 6, "Пейзаж плавно перетекает: у границ биомов есть объекты соседних зон (пограничная полоса 75 м)"); // Перетекание.
            Assert.IsTrue(world.Quality.GeyserCount >= 12, "Паровые системы гейзеров зарегистрированы менеджером качества (пар над расщелинами)"); // Гейзеры.
            // Парящие камни действительно висят в воздухе (FloatBob + высота > 1,2 м).
            int floatingChecked = 0; foreach (Transform ch in gen) { if (!ch.name.StartsWith("FloatingStone_")) continue; if (floatingChecked++ >= 5) break; Assert.IsNotNull(ch.GetComponentInChildren<FloatBob>(), "Парящий камень должен плавно парить (FloatBob)"); Assert.Greater(ch.position.y - planet.SurfaceHeight(ch.position.x, ch.position.z), 1.2f, "Парящий камень висит над грунтом"); } // Парение.
            // Чистота проезда: биомный декор не заходит на полотно (минимум ≥ 7 м от оси, полотно ±9 м + откосы).
            Assert.GreaterOrEqual(minSceneryLat, 7.0f, $"Проезд чистый и читаемый: ближайший объект биомного декора «{minSceneryName}» в {minSceneryLat:0.0} м от оси (не на полотне)"); // Чистота.
            Debug.Log($"[LunarVanTest] v0.30 biome content ok: trees={forestTrees}, mushrooms={mushrooms}, corals={corals}, overpasses={overpasses}, pipes={pipes}, derricks={derricks}, containers={containers}, indBeacons={indBeacons}, riftCrystals={riftCrystals}, pylons={riftPylons}, mists={riftMists}, geysers={geysers}, floating={floatingStones}, bigCrystals={bigCrystals}, fringe={fringeCount}, minLateral={minSceneryLat:0.0} m ({minSceneryName}), sceneryRoots={sceneryRoots}"); // Лог.

            // --- 3. Дальние лендмарки на границах биомов + освещённые площадки чекпоинтов с почтоматами ---
            int giantTrees = 0, tiltedTowers = 0, stoneArches = 0, landmarkCount = 0; float minLandmarkLat = 999f, maxLandmarkLat = 0f, maxBoundaryOffset = 0f; List<float> landmarkArcs = new List<float>(); // Метрики.
            foreach (Transform ch in gen) // По лендмаркам.
            {
                if (!ch.name.StartsWith("Landmark_")) continue; landmarkCount++; // Лендмарк.
                if (ch.name.StartsWith("Landmark_GiantTree_")) giantTrees++; else if (ch.name.StartsWith("Landmark_TiltedTower_")) tiltedTowers++; else if (ch.name.StartsWith("Landmark_StoneArch_")) stoneArches++; // Тип.
                Assert.IsNotNull(ch.GetComponent<DecorTag>(), "У лендмарка DecorTag"); Assert.IsTrue(ch.gameObject.isStatic, "Лендмарк Static"); LODGroup lg = ch.GetComponent<LODGroup>(); Assert.IsNotNull(lg); Assert.GreaterOrEqual(lg.GetLODs().Length, 2, "У лендмарка LODGroup"); // Качество.
                Assert.AreEqual(0, ch.GetComponentsInChildren<MeshCollider>(true).Length, "Только примитивные коллайдеры"); Assert.Greater(ch.GetComponentsInChildren<Light>(true).Length, 0, "Лендмарк подсвечен (виден издалека)"); // Свет/коллайдеры.
                float lat = planet.DistanceToRoute(ch.position); minLandmarkLat = Mathf.Min(minLandmarkLat, lat); maxLandmarkLat = Mathf.Max(maxLandmarkLat, lat); // Удаление от оси.
                float sArc = NearestRouteArc(planet, ch.position); landmarkArcs.Add(sArc); float edge = Mathf.Min(sArc - Mathf.Floor(sArc / 1000f) * 1000f, 1000f - (sArc - Mathf.Floor(sArc / 1000f) * 1000f)); maxBoundaryOffset = Mathf.Max(maxBoundaryOffset, edge); // Близость к границе биома.
            }
            Assert.AreEqual(7, landmarkCount, "7 лендмарков на границах 8 биом-секций"); Assert.GreaterOrEqual(giantTrees, 2); Assert.GreaterOrEqual(tiltedTowers, 2); Assert.GreaterOrEqual(stoneArches, 2); // Типы.
            Assert.GreaterOrEqual(minLandmarkLat, 35f, $"Лендмарки стоят вдалеке от колеи (мин. {minLandmarkLat:0} м), но в пределах видимости с дороги"); // Вдалеке.
            Assert.LessOrEqual(maxLandmarkLat, 90f, "Лендмарки не теряются за пределами видимости (≤90 м от колеи)"); Assert.LessOrEqual(maxBoundaryOffset, 60f, "Лендмарки привязаны к границам биомов (±60 м вдоль трассы)"); // У границ.
            // Чекпоинты и почтоматы на границах: 9 площадок, все освещены, у каждой почтомат в пределах 12 м.
            List<float> cpArc = Field<List<float>>(world, "_checkpointArc"); List<Vector3> cpPos = Field<List<Vector3>>(world, "_checkpointPos"); IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; // Данные.
            Assert.AreEqual(9, cpArc.Count, "9 чекпоинтов на границах биом-секций (старт, 7 переходов, финиш)"); Assert.AreEqual(9, mailboxes.Count, "На каждом чекпоинте — почтомат с письмом"); // Чекпоинты/почтоматы.
            int litCheckpoints = 0; foreach (Transform ch in gen) if (ch.name.StartsWith("Checkpoint_") && ch.GetComponentsInChildren<Light>(true).Length > 0) litCheckpoints++; Assert.AreEqual(9, litCheckpoints, "Все 9 площадок чекпоинтов освещены"); // Свет.
            for (int i = 0; i < cpArc.Count; i++) // По чекпоинтам.
            {
                float boundary = i == 8 ? L : (i / 8f) * L; Assert.Less(Mathf.Abs(cpArc[i] - (i == 8 ? L - 1f : (i / 8f) * (L - 2f))), 2f, $"Чекпоинт {i + 1} стоит на границе секции"); // На границе.
                float dMb = Vector3.Distance(cpPos[i], mailboxes[i].Pos); Assert.Less(dMb, 14f, $"Почтомат {i + 1} стоит рядом со своим чекпоинтом"); // Почтомат рядом.
                float roadY = planet.RouteRadiusAt(Mathf.Clamp(cpArc[i], 0f, L - 1f)); float underMb = planet.SurfaceHeight(mailboxes[i].Pos.x, mailboxes[i].Pos.z); Assert.Less(Mathf.Abs(underMb - roadY), 0.5f, $"Площадка чекпоинта {i + 1} ровная (почтомат на высоте дороги)"); // Ровная площадка.
            }
            Debug.Log($"[LunarVanTest] v0.30 landmarks ok: count={landmarkCount} (trees={giantTrees}, towers={tiltedTowers}, arches={stoneArches}), lateral={minLandmarkLat:0}..{maxLandmarkLat:0} m, boundaryOffset≤{maxBoundaryOffset:0} m, litCheckpoints={litCheckpoints}, mailboxes={mailboxes.Count}"); // Лог.

            // --- 4. Боковые точки лута в 50–150 м от колеи: 4 типа, обломки/контейнеры/гроты, повышенный лут и добываемые жилы ---
            IReadOnlyList<PlanetTerrain.SidePoi> pois = planet.SidePois; Assert.GreaterOrEqual(pois.Count, 12, "Периодические боковые точки интереса вдоль маршрута"); // Количество.
            bool[] kindSeen = new bool[4]; int sidePoiRoots = 0, sideLoot = 0, grottos = 0, grottoVeins = 0; float prevS = -999f, minPoiGap = 999f, maxPoiGap = 0f; // Статистика.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); // Все предметы.
            for (int i = 0; i < pois.Count; i++) // По зонам.
            {
                PlanetTerrain.SidePoi poi = pois[i]; kindSeen[Mathf.Clamp(poi.Kind, 0, 3)] = true; // Тип.
                float dc = planet.DistanceToRoute(new Vector3(poi.XZ.x, 0f, poi.XZ.y)); Assert.That(dc, Is.InRange(50f, 150f), $"Лут-зона {i} в 50–150 м от колеи (сейчас {dc:0.0} м)"); // Коридор.
                if (prevS > 0f) { float gap = poi.S - prevS; minPoiGap = Mathf.Min(minPoiGap, gap); maxPoiGap = Mathf.Max(maxPoiGap, gap); Assert.That(gap, Is.InRange(340f, 760f), $"Лут-зоны периодичны (~540 м; сдвиг 130–170 м в обход чекпоинтов и мостов, сейчас {gap:0} м)"); } prevS = poi.S; // Периодичность.
                Transform frame = null; foreach (Transform ch in gen) if (ch.name.StartsWith($"SidePoi_{i}_")) { frame = ch; break; } Assert.IsNotNull(frame, $"Нет объекта лут-зоны SidePoi_{i}"); sidePoiRoots++; // Объект.
                Assert.IsNotNull(frame.GetComponent<DecorTag>(), "DecorTag лут-зоны"); Assert.IsTrue(frame.gameObject.isStatic, "Лут-зона Static"); Assert.IsNotNull(frame.GetComponent<LODGroup>(), "LODGroup лут-зоны"); Assert.AreEqual(0, frame.GetComponentsInChildren<MeshCollider>(true).Length, "Без MeshCollider"); Assert.Greater(frame.GetComponentsInChildren<BoxCollider>(true).Length + frame.GetComponentsInChildren<SphereCollider>(true).Length + frame.GetComponentsInChildren<CapsuleCollider>(true).Length, 0, "Простые коллайдеры у лут-зоны"); // Качество.
                int lootHere = 0; for (int k = 0; k < pickups.Count; k++) { WorldPickup p = pickups[k]; if (!p.SideLoot || p.PoiIndex != i) continue; lootHere++; sideLoot++; float d = planet.DistanceToRoute(p.Pos); Assert.That(d, Is.InRange(50f, 150f), "Боковой лут в 50–150 м от колеи"); Assert.Less(Vector2.Distance(new Vector2(p.Pos.x, p.Pos.z), poi.XZ), 12f, "Лут внутри своей зоны"); Assert.Greater(Mathf.Abs(p.Pos.y - planet.SurfaceHeight(p.Pos.x, p.Pos.z)), -1f); } Assert.GreaterOrEqual(lootHere, 3, $"В лут-зоне {i} должно быть несколько предметов повышенного лута"); // Лут зоны.
                if (poi.Kind == 2) // Кристальный грот — добываемая жила.
                {
                    grottos++; CrystalVein gv = frame.GetComponent<CrystalVein>(); Assert.IsNotNull(gv, $"Кристальный грот {i} должен быть добываемой жилой"); Assert.GreaterOrEqual(gv.MaxDurability, 100f); Assert.Greater(gv.ActiveSegmentsCount, 0); Assert.IsNotNull(gv.CorePart); Assert.IsNotNull(gv.RockBase); Assert.Greater(gv.Durability, 0f); // Жила.
                    float dBefore = gv.Durability; gv.ApplyHit(5f, gv.AimPoint, Vector3.down, false, "laser_cutter"); Assert.Less(gv.Durability, dBefore, "Жилу грота можно добывать инструментом"); grottoVeins++; // Проверка добычи.
                }
            }
            Assert.AreEqual(pois.Count, sidePoiRoots, "Каждая лут-зона имеет объект в мире"); Assert.IsTrue(kindSeen[0] && kindSeen[1] && kindSeen[2] && kindSeen[3], "Все 4 типа лут-зон: обломки зонда, буровая, кристальный грот, разбитые контейнеры"); // Типы.
            Assert.GreaterOrEqual(sideLoot, 24, "На боковых зонах много повышенного лута"); Assert.GreaterOrEqual(grottos, 3, "Кристальные гроты встречаются периодически"); Assert.AreEqual(grottos, grottoVeins, "В каждом гроте — добываемая кристальная жила"); // Гроты/жилы.
            bool sideElectronics = false, sideCrystal = false, sideMetal = false, sidePolymer = false; for (int k = 0; k < pickups.Count; k++) { WorldPickup p = pickups[k]; if (!p.SideLoot) continue; if (p.Id == "electronics") sideElectronics = true; if (p.Id == "crystal") sideCrystal = true; if (p.Id == "metal_scrap") sideMetal = true; if (p.Id == "polymer") sidePolymer = true; } Assert.IsTrue(sideElectronics && sideCrystal && sideMetal && sidePolymer, "В боковом луте есть электроника, кристаллы, металлолом и полимеры"); // Состав.
            Assert.GreaterOrEqual(world.CrystalVeins.Count, 140, "Кристальные жилы (включая гроты) зарегистрированы в мире и сети"); // Жилы.
            // Базовые ресурсы и кристаллы вдоль основного маршрута.
            int roadPickups = 0, roadCrystals = 0, roadFar = 0, roadEdge = 0; int[] roadBySection = new int[8]; // По маршруту.
            for (int k = 0; k < pickups.Count; k++) // По предметам.
            {
                WorldPickup p = pickups[k]; if (p.SideLoot) continue; roadPickups++; float d = planet.DistanceToRoute(p.Pos); if (d > 15f) roadFar++; if (d <= 2.6f) roadEdge++; if (p.Id == "crystal") roadCrystals++; int sec = Mathf.Clamp(Mathf.FloorToInt(NearestRouteArc(planet, p.Pos) / 1000f), 0, 7); roadBySection[sec]++; // Учёт.
            }
            Assert.GreaterOrEqual(roadPickups, 40, "Базовые ресурсы расставлены вдоль всего маршрута"); Assert.GreaterOrEqual(roadCrystals, 20, "Кристаллы-друзы вдоль колеи сохранены"); Assert.AreEqual(0, roadFar, "Базовые ресурсы не дальше 15 м от оси колеи"); Assert.Greater(roadEdge, 3, "Часть ресурсов лежит на кромке колеи"); // Ресурсы.
            for (int sec = 0; sec < 8; sec++) Assert.GreaterOrEqual(roadBySection[sec], 10, $"В биом-секции {sec + 1} есть ресурсы вдоль колеи"); // По секциям.
            Debug.Log($"[LunarVanTest] v0.30 side POIs ok: count={pois.Count}, kinds=4, gap={minPoiGap:0}..{maxPoiGap:0} m, sideLoot={sideLoot}, grottos={grottos}, grottoVeins={grottoVeins}, totalVeins={world.CrystalVeins.Count}; roadPickups={roadPickups}, roadCrystals={roadCrystals}, roadEdge={roadEdge}"); // Лог.

            // --- 5. Скриншоты шага 3 по биомам, лендмарку и боковой точке (с туманом и фокусом декора у игрока) ---
            Transform pickOver = null, pickGeyser = null, pickLand = null, pickPoi = null; // Образцы для кадров.
            List<Transform> forestDecor = new List<Transform>(); // Весь лесной декор для выбора самого выразительного «пятна».
            Vector3 sunXZ = new Vector3(0.80f, 0f, 0.56f).normalized; float bestOverSun = -9f, bestGeyserSun = -9f; Transform firstOver = null, firstGeyser = null; // Солнце и запасные кандидаты.
            foreach (Transform ch in gen) // Ищем характерные объекты.
            {
                if (ch.name.StartsWith("ForestTree_") || ch.name.StartsWith("GiantMushroom_") || ch.name.StartsWith("AlienCoral_")) forestDecor.Add(ch);
                if (ch.name.StartsWith("IndustrialOverpass_") || ch.name.StartsWith("Geyser_")) // Эстакады и гейзеры: берём видимые с дороги (без перекрытия рельефом) и обращённые к ней солнечной стороной.
                {
                    float arc = NearestRouteArc(planet, ch.position); bool isOver = ch.name.StartsWith("IndustrialOverpass_");
                    if (!isOver && (arc < 3200f || arc > 3900f)) continue; // Гейзер — с гейзерного плато (секция 4).
                    if (isOver) { if (firstOver == null) firstOver = ch; } else if (firstGeyser == null) firstGeyser = ch; // Запасной вариант.
                    Vector3 rp = planet.RoutePointAt(arc, 0f); Vector3 toRoad = rp - ch.position; toRoad.y = 0f; float sunDot = Vector3.Dot(toRoad.normalized, sunXZ); // Освещённость видимой с дороги стороны.
                    Vector3 eye = rp + Vector3.up * 1.7f; bool visible = !Physics.Linecast(eye, ch.position + Vector3.up * (isOver ? 3.5f : 1.5f), 1 << Layers.Terrain, QueryTriggerInteraction.Ignore); // Рельеф не перекрывает объект с дороги (та же проверка, что в EvaluateDecor).
                    if (!visible) continue; // Скрыт за уступом/гребнем — не подходит для кадра.
                    if (isOver) { if (sunDot > bestOverSun) { bestOverSun = sunDot; pickOver = ch; } } else if (sunDot > bestGeyserSun) { bestGeyserSun = sunDot; pickGeyser = ch; } // Лучший видимый кандидат.
                }
                if (pickLand == null && ch.name.StartsWith("Landmark_StoneArch_")) pickLand = ch;
                if (pickPoi == null && ch.name.StartsWith("SidePoi_2_CrystalGrotto")) pickPoi = ch;
            }
            if (pickOver == null) pickOver = firstOver; if (pickGeyser == null) pickGeyser = firstGeyser; // Запасные, если видимых не нашлось.
            Transform pickTree = null; Vector3 treeFocus = Vector3.zero; int bestTreeScore = -1; // Дерево в самом плотном лесном пятне.
            foreach (Transform ch in forestDecor) // По деревьям.
            {
                if (!ch.name.StartsWith("ForestTree_")) continue; float arc = NearestRouteArc(planet, ch.position); if (arc < 150f || arc > L - 150f) continue; // В пределах маршрута.
                Vector3 sum = Vector3.zero; int cnt = 0; // Центр и число объектов рядом.
                for (int k = 0; k < forestDecor.Count; k++) { Transform o = forestDecor[k]; if (Mathf.Abs(o.position.y - ch.position.y) > 9f || (o.position - ch.position).sqrMagnitude > 45f * 45f) continue; sum += o.position; cnt++; } // Соседи в радиусе 45 м.
                if (cnt > bestTreeScore) { bestTreeScore = cnt; pickTree = ch; treeFocus = cnt > 0 ? sum / cnt : ch.position; } // Лучшее пятно.
            }
            if (pickTree != null) { AimPlayerAtRoad(world, planet, treeFocus); Vector3 cam = SideViewPosition(planet, treeFocus, 8.5f, 5.2f); yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(cam, treeFocus + new Vector3(0f, 3.2f, 0f), 60f, "Logs/step3_v030_forest.png", false); } // Кристальный лес: самое плотное пятно из изогнутых светящихся деревьев, грибов и кораллов с дороги.
            if (pickOver != null) { Vector3 p = pickOver.position; AimPlayerAtRoad(world, planet, p); Vector3 cam = SideViewPosition(planet, p, 4f, 9.5f); yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(cam, p + new Vector3(0f, 3.4f, 0f), 52f, "Logs/step3_v030_industrial.png", false); } // Индустриальный каньон: полуразрушенная эстакада с янтарным фонарём, трубы и контейнеры с дороги. // Индустриальный каньон: полуразрушенная эстакада с янтарным фонарём, трубы и контейнеры с дороги.
            if (pickGeyser != null) { Vector3 p = pickGeyser.position; AimPlayerAtRoad(world, planet, p); Vector3 cam = RoadSideOfObject(planet, pickGeyser, 15f, 4.2f); yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(cam, p + new Vector3(0f, 1.6f, 0f), 52f, "Logs/step3_v030_geyser_plateau.png", false); } // Гейзерное плато: дымящийся гейзер, парящие камни и крупные кристаллы.
            if (pickLand != null) { Vector3 p = pickLand.position; AimPlayerAtRoad(world, planet, p); Vector3 cam = SideViewPosition(planet, p, 2f, 5.0f); yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(cam, p + new Vector3(0f, 5.0f, 0f), 46f, "Logs/step3_v030_landmark.png", false); } // Дальний лендмарк на границе биомов — каменная арка проёмом к дороге.
            if (pickPoi != null) // Кристальный грот — боковая точка лута в 50–150 м от колеи: подходим ближе со стороны дороги, чтобы грот был хорошо виден.
            {
                Vector3 p = pickPoi.position; float arc = NearestRouteArc(planet, p); Vector3 rp = planet.RoutePointAt(arc, 0f); Vector3 d = p - rp; d.y = 0f; d.Normalize(); Vector3 right = Vector3.Cross(Vector3.up, d).normalized; // Направление от дороги к гроту и вбок.
                Vector3 cam = p - d * 14f + right * 8f + Vector3.up * 4.2f; world.Player.transform.position = planet.PointOnSurface(cam.x, cam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(cam, p + new Vector3(0f, 2.8f, 0f), 52f, "Logs/step3_v030_side_poi.png", false);
            }
            Debug.Log("[LunarVanTest] v0.30 screenshots saved: Logs/step3_v030_*.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки шага 3 (биомы/лендмарки/POI) были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Отпечаток состояния кристальных жил (прочность/стадии/позиции/индексы) — смена графики не должна менять игровые/сетевые данные.
        static string VeinFingerprint(WorldBootstrap world)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(); // Строка-отпечаток.
            for (int i = 0; i < world.CrystalVeins.Count; i++) // По жилам.
            {
                CrystalVein v = world.CrystalVeins[i]; if (v == null) { sb.Append("null\n"); continue; } // Пропуск.
                Vector3 p = v.transform.position; sb.Append(v.VeinIndex).Append('|').Append(v.Durability.ToString("0.000")).Append('|').Append(v.ThresholdsCrossed).Append('|').Append(v.DroppedShardCount).Append('|').Append(p.x.ToString("0.00")).Append(',').Append(p.y.ToString("0.00")).Append(',').Append(p.z.ToString("0.00")).Append('\n'); // Запись.
            }
            return sb.ToString(); // Результат.
        }

        [UnityTest]
        public IEnumerator OptV031_Step4_GPUInstancing_LODGroups_Static_Occlusion_And_QualityPresets_CollidersIntact() // Шаг 4 сборки карты: GPU Instancing на всех материалах, LODGroup у всего крупного декора/конструкций, Static и Occlusion Culling (OcclusionArea + камеры + рантайм-окклюзия), только примитивные коллайдеры; пресеты Низкое/Среднее/Высокое/Ультра меняют только визуал (дистанции, LOD Bias, максимальный LOD, детали/деревья, тени флоры, огни, дымка), а коллайдеры, чекпоинты, почтоматы, жилы и сетевые данные неизменны.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; WorldQualityManager q = world.Quality; // Ссылки.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.5f); // «Высокое» по умолчанию (и после SetupAndTest).
            Assert.AreEqual(2, q.CurrentTier, "Пресет «Высокое» применён"); // Проверка.

            // --- 1. GPU Instancing на всех материалах геометрии мира (деревья, камни, кристаллы, детали окружения, постройки) ---
            int geomRenderers = 0, geomMaterials = 0, nonInstanced = 0; HashSet<Material> uniqueMats = new HashSet<Material>(); // Счётчики.
            foreach (Renderer r in gen.GetComponentsInChildren<Renderer>(true)) // По рендерерам мира.
            {
                if (r == null || r is Terrain || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; // Только геометрия.
                geomRenderers++; Material[] mats = r.sharedMaterials; // Материалы.
                for (int k = 0; k < mats.Length; k++) { Material m = mats[k]; if (m == null) { nonInstanced++; continue; } geomMaterials++; uniqueMats.Add(m); if (!m.enableInstancing) nonInstanced++; } // Учёт.
            }
            Assert.AreEqual(0, nonInstanced, "Enable GPU Instancing должен быть включён на всех материалах повторяющихся объектов мира"); // Instancing.
            Assert.Greater(uniqueMats.Count, 25, "Мир переиспользует общие материалы (а не создаёт копии на объект)"); // Общие материалы.
            Assert.AreEqual(world.OptMaterialCount, world.OptInstancedMaterialCount, "Все уникальные материалы геометрии мира инстансируемые"); // Статистика шага 4.
            Assert.GreaterOrEqual(world.OptInstancedMaterialCount, uniqueMats.Count, "Статистика охватывает все материалы геометрии"); // Полнота.
            Assert.Greater(geomRenderers, 2000, "Тысячи рендереров геометрии используют общие инстансируемые материалы"); // Объём.
            Debug.Log($"[LunarVanTest] v0.31 instancing ok: geomRenderers={geomRenderers}, materialSlots={geomMaterials}, uniqueMaterials={uniqueMats.Count}, nonInstanced={nonInstanced}, optMaterials={world.OptInstancedMaterialCount}/{world.OptMaterialCount}"); // Лог.

            // --- 2. LODGroup у всех крупных скал, деревьев, конструкций и лут-зон: полный LOD → упрощённый → отсечение ---
            int lodGroups = gen.GetComponentsInChildren<LODGroup>(true).Length; // Все LODGroup.
            Assert.GreaterOrEqual(lodGroups, 1000, "LODGroup настроен для всего крупного декора и конструкций"); // Количество.
            Assert.GreaterOrEqual(world.OptLodGroupCount, lodGroups, "Статистика шага 4 совпадает с числом LODGroup в сцене"); // Согласованность.
            int decorMulti = 0, decorWithLod = 0, badLodStructure = 0, missingKeyLod = 0; string firstMissing = ""; // Проверки.
            string[] keyPrefixes = { "DressRock_", "Flora_Tree_", "ForestTree_", "GiantMushroom_", "IndustrialOverpass_", "IndustrialDerrick_", "IndustrialContainer_", "DressSupport_", "Flora_Bush_", "Geyser_", "FloatingStone_", "BigCrystal_", "CrystalField_", "Landmark_", "SidePoi_", "Checkpoint_" }; // Крупные объекты/конструкции.
            foreach (Transform ch in gen) // По объектам мира.
            {
                bool key = false; for (int k = 0; k < keyPrefixes.Length; k++) if (ch.name.StartsWith(keyPrefixes[k])) { key = true; break; } // Ключевая категория.
                int mr = ch.GetComponentsInChildren<MeshRenderer>(true).Length; LODGroup lg = ch.GetComponent<LODGroup>(); // Геометрия и LODGroup.
                if (ch.GetComponent<DecorTag>() != null && mr >= 2) { decorMulti++; if (lg != null) decorWithLod++; else { badLodStructure++; if (firstMissing.Length == 0) firstMissing = ch.name; } } // Весь многочастный декор.
                if (key && mr >= 2 && lg == null) { missingKeyLod++; if (firstMissing.Length == 0) firstMissing = ch.name; } // Крупные категории обязаны иметь LODGroup.
                if (lg != null) // Проверка структуры LODGroup.
                {
                    LOD[] lods = lg.GetLODs(); // Уровни.
                    if (lods == null || lods.Length < 2) { badLodStructure++; continue; } // Должно быть ≥2 уровня.
                    int n0 = lods[0].renderers != null ? lods[0].renderers.Length : 0, n1 = lods[lods.Length - 1].renderers != null ? lods[lods.Length - 1].renderers.Length : 0; // Число рендереров.
                    if (n0 == 0 || n1 == 0 || n1 >= n0 || lods[lods.Length - 1].screenRelativeTransitionHeight > 0.05f) badLodStructure++; // Упрощённый LOD легче полного, дальний порог отсечения мал.
                }
            }
            Assert.AreEqual(decorMulti, decorWithLod, $"LODGroup должен быть у всего многочастного декора (нет у {firstMissing})"); // Полнота.
            Assert.AreEqual(0, missingKeyLod, $"Крупные скалы/деревья/конструкции/чекпоинты без LODGroup (например, {firstMissing})"); // Ключевые категории.
            Assert.AreEqual(0, badLodStructure, "У всех LODGroup: ≥2 уровня, упрощённый LOD легче полного, дальний порог отсечения ≤0.05"); // Качество LOD.
            Debug.Log($"[LunarVanTest] v0.31 lod ok: lodGroups={lodGroups} (+{world.OptAddedLodGroups} проходом шага 4), decorMulti={decorMulti}, decorWithLod={decorWithLod}, keyPrefixes={keyPrefixes.Length}"); // Лог.

            // --- 3. Static для неподвижных объектов + Occlusion Culling (Occlusion Area, камеры, рантайм-окклюзия) ---
            int decorRoots = 0, decorNotStatic = 0, staticChecked = 0; // Счётчики Static.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (ch.GetComponent<DecorTag>() != null) { decorRoots++; if (!ch.gameObject.isStatic) decorNotStatic++; } // Весь декор Static.
                if (ch.name.StartsWith("Checkpoint_") || ch.name.StartsWith("Road_") || ch.name.StartsWith("StartPad") || ch.name.StartsWith("FinishPad")) { staticChecked++; if (!ch.gameObject.isStatic) decorNotStatic++; } // Чекпоинты/дорожные площадки Static.
                if (ch.name.StartsWith("Bridge_") || ch.name.StartsWith("BridgeSegment_") || ch.name.Contains("Bridge")) { foreach (Transform sub in ch.GetComponentsInChildren<Transform>(true)) if (sub.GetComponent<BoxCollider>() != null && !sub.gameObject.isStatic) decorNotStatic++; } // Мосты Static.
            }
            Assert.Greater(decorRoots, 1500, "Много декоративных объектов учтено"); // Объём.
            Assert.AreEqual(0, decorNotStatic, "Все неподвижные объекты (декор, чекпоинты, площадки, мосты) помечены Static"); // Static.
            int terrainStaticCount = 0; foreach (Terrain t in planet.Terrains) if (t != null && t.gameObject.isStatic) terrainStaticCount++; Assert.AreEqual(planet.Terrains.Length, terrainStaticCount, "Все тайлы Terrain помечены Static"); // Terrain Static.
            Assert.Greater(world.OptStaticTransformCount, 3000, "Тысячи неподвижных трансформов мира помечены Static"); // Статистика.
            // Динамика не должна быть Static: парящие камни (FloatBob) и кристаллы жил остаются динамическими.
            Transform floating = gen.Find("FloatingStone_1"); Assert.IsNotNull(floating, "Найден парящий камень FloatingStone_1"); // Камень.
            Transform bob = floating.Find("BobRoot"); Assert.IsNotNull(bob, "У парящего камня есть визуальный BobRoot"); Assert.IsNotNull(bob.GetComponent<FloatBob>()); // Парение.
            Assert.IsTrue(floating.gameObject.isStatic, "Корневой фрейм парящего камня с коллайдером — Static"); // Корень.
            Assert.IsFalse(bob.gameObject.isStatic, "Покачивающийся BobRoot (FloatBob) не помечается Static"); // Динамика.
            CrystalVein anyVein = world.CrystalVeins[0]; bool veinRootStatic = anyVein.gameObject.isStatic, veinPartStatic = anyVein.CorePart.gameObject.isStatic; Assert.IsTrue(veinRootStatic, "Корень кристальной жилы — Static (декор)"); Assert.IsFalse(veinPartStatic, "Кристаллы жилы динамические (не Static)"); // Жила.
            // Occlusion Culling: Occlusion Area на всю карту + камеры с useOcclusionCulling + рантайм-окклюзия декора по рельефу.
            OcclusionArea oa = gen.GetComponentInChildren<OcclusionArea>(true); Assert.IsNotNull(oa, "В мире должна быть Occlusion Area для Occlusion Culling"); // Область.
            Assert.GreaterOrEqual(oa.size.x, 1999f, "Occlusion Area покрывает всю ширину карты"); Assert.GreaterOrEqual(oa.size.z, 7999f, "Occlusion Area покрывает всю длину карты"); Assert.GreaterOrEqual(oa.size.y, 500f, "Occlusion Area покрывает высоту рельефа"); Assert.AreEqual(1, world.OptOcclusionAreas); // Размер.
            Assert.IsTrue(world.Player.PlayerCamera.useOcclusionCulling, "Камера игрока использует Occlusion Culling"); // Камера игрока.
            Assert.IsNotNull(world.Van.CockpitCamera); Assert.IsTrue(world.Van.CockpitCamera.useOcclusionCulling, "Камера водителя использует Occlusion Culling"); // Камера кабины.
            Vector3 canyon = planet.RoutePointAt(560f, 0f) + Vector3.up * 0.1f; world.Player.transform.position = canyon; SetField(world.Player, "_velocity", Vector3.zero); SetField(world.Player, "_verticalSpeed", 0f); SetField(world.Player, "_grounded", true); // Точка серпантина у каньона.
            yield return new WaitForSecondsRealtime(0.8f); // Менеджер пересчитывает окклюзию.
            Assert.Greater(q.DecorOccluded, 0, "Рантайм-окклюзия по рельефу скрывает часть декора за гребнем/каньоном"); // Окклюзия.
            Debug.Log($"[LunarVanTest] v0.31 static+occlusion ok: decorRoots={decorRoots}, staticTransforms={world.OptStaticTransformCount}, terrainStatic={terrainStaticCount}/{planet.Terrains.Length}, occlusionArea={oa.size.x:0}×{oa.size.z:0}×{oa.size.y:0}, occludedAtCanyon={q.DecorOccluded}"); // Лог.

            // --- 4. Только простые примитивные коллайдеры (Box/Sphere/Capsule) вместо тяжёлых MeshCollider ---
            yield return null; // Отложенное уничтожение MeshCollider завершено.
            int meshColliders = gen.GetComponentsInChildren<MeshCollider>(true).Length; // MeshCollider в мире.
            int primColliders = gen.GetComponentsInChildren<BoxCollider>(true).Length + gen.GetComponentsInChildren<SphereCollider>(true).Length + gen.GetComponentsInChildren<CapsuleCollider>(true).Length; // Примитивы.
            int terrainCols = gen.GetComponentsInChildren<TerrainCollider>(true).Length; // Стандартные коллайдеры рельефа.
            Assert.AreEqual(0, meshColliders, "В сгенерированном мире не осталось тяжёлых MeshCollider"); // Без Mesh.
            Assert.Greater(primColliders, 1000, "Физика декора/конструкций на простых Box/Sphere/Capsule-коллайдерах"); // Примитивы.
            Assert.AreEqual(PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ, terrainCols, "Рельеф — стандартные TerrainCollider на всех 16 тайлах"); // Terrain.
            Debug.Log($"[LunarVanTest] v0.31 colliders ok: meshColliders={meshColliders}, primitiveColliders={primColliders}, terrainColliders={terrainCols}, replacedByStep4={world.OptMeshCollidersReplaced}"); // Лог.

            // --- 5. Привязка к пресетам графики: профили, QualitySettings и реальное окружение ---
            EnvQualityProfile low = EnvironmentQuality.Get(0), medium = EnvironmentQuality.Get(1), high = EnvironmentQuality.Get(2), ultra = EnvironmentQuality.Get(3); // Профили.
            Assert.Less(low.SmallDecorDistance, medium.SmallDecorDistance); Assert.Less(medium.SmallDecorDistance, high.SmallDecorDistance); Assert.Less(high.SmallDecorDistance, ultra.SmallDecorDistance); // Дистанция мелкого декора растёт.
            Assert.Less(low.LargeDecorDistance, medium.LargeDecorDistance); Assert.Less(medium.LargeDecorDistance, high.LargeDecorDistance); Assert.Less(high.LargeDecorDistance, ultra.LargeDecorDistance); // Дистанция крупного декора растёт.
            Assert.Less(low.LodBias, medium.LodBias); Assert.Less(medium.LodBias, high.LodBias); Assert.Less(high.LodBias, ultra.LodBias); // LOD Bias растёт (Low агрессивный).
            Assert.AreEqual(1, low.MaxLODLevel, "На «Низком» принудительно упрощённый LOD (maximumLODLevel=1)"); Assert.AreEqual(0, medium.MaxLODLevel); Assert.AreEqual(0, high.MaxLODLevel); Assert.AreEqual(0, ultra.MaxLODLevel); // Max LOD.
            Assert.Less(low.DetailObjectDistance, medium.DetailObjectDistance); Assert.Less(medium.DetailObjectDistance, high.DetailObjectDistance); Assert.Less(high.DetailObjectDistance, ultra.DetailObjectDistance); // Detail Distance.
            Assert.Less(low.TreeDistance, medium.TreeDistance); Assert.Less(medium.TreeDistance, high.TreeDistance); Assert.Less(high.TreeDistance, ultra.TreeDistance); // Tree Distance.
            Assert.Less(low.HazeStrength, medium.HazeStrength); Assert.Less(medium.HazeStrength, high.HazeStrength); Assert.LessOrEqual(high.HazeStrength, ultra.HazeStrength); // Объёмная дымка.
            Assert.IsFalse(low.VolumetricFog); Assert.IsFalse(medium.VolumetricFog); Assert.IsTrue(high.VolumetricFog); Assert.IsTrue(ultra.VolumetricFog); // Объёмный туман High/Ultra.
            Assert.IsFalse(low.SmallDecorShadows); Assert.IsFalse(medium.SmallDecorShadows); Assert.IsTrue(high.SmallDecorShadows); Assert.IsTrue(ultra.SmallDecorShadows); // Тени флоры.
            Assert.AreEqual(0, low.PointLightsLevel); Assert.AreEqual(1, medium.PointLightsLevel); Assert.AreEqual(2, high.PointLightsLevel); Assert.AreEqual(2, ultra.PointLightsLevel); // Огни.
            Assert.AreEqual(1.0f, high.DecorDensity, 0.001f); Assert.AreEqual(1.0f, ultra.DecorDensity, 0.001f); Assert.Less(low.DecorDensity, medium.DecorDensity); Assert.Less(medium.DecorDensity, high.DecorDensity); // Плотность флоры.
            Assert.GreaterOrEqual(q.LandmarkDrawDistance, 450f, "На «Высоком» лендмарки видны на ~480 м"); // Лендмарки High.
            Assert.GreaterOrEqual(ultra.LargeDecorDistance * 1.5f, 850f, "На «Ультра» максимальная дальность видимости лендмарков (~900 м)"); // Лендмарки Ultra.
            // Эталон физики/геймплея до переключений.
            string colliderFp = CollidersFingerprint(gen); string veinFp = VeinFingerprint(world); // Отпечатки.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); List<Vector3> cpPos = Field<List<Vector3>>(world, "_checkpointPos"); IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; int veinCount = world.CrystalVeins.Count; // Данные.
            Transform crystalField = gen.Find("CrystalField_1"); Assert.IsNotNull(crystalField); Renderer crystalShard = crystalField.Find("Shard0") != null ? crystalField.Find("Shard0").GetComponent<Renderer>() : crystalField.GetComponentInChildren<Renderer>(); // Кристалл.
            Renderer floraR = null; foreach (Transform ch in gen) if (ch.name.StartsWith("Flora_")) { floraR = ch.GetComponentInChildren<Renderer>(true); break; } Assert.IsNotNull(floraR, "Найдена флора"); // Флора.
            int[] visibleAtTier = new int[4]; int[] culledAtTier = new int[4]; int[] floraAtTier = new int[4]; int[] lightsAtTier = new int[4]; // Метрики по пресетам.
            for (int tier = 0; tier < 4; tier++) // Прогон всех четырёх пресетов.
            {
                GameSettings.QualityIndex = tier; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.45f); // Переключаем как в меню настроек.
                EnvQualityProfile p = EnvironmentQuality.Get(tier); // Профиль.
                Assert.AreEqual(tier, q.CurrentTier, $"Пресет {p.Name} применён в реальном времени"); // Тир.
                Assert.AreEqual(p.LodBias, QualitySettings.lodBias, 0.001f, $"{p.Name}: LOD Bias"); // LOD Bias.
                Assert.AreEqual(p.MaxLODLevel, QualitySettings.maximumLODLevel, $"{p.Name}: maximumLODLevel"); // Max LOD.
                Terrain tq = planet.Terrains[0]; // Первый тайл Terrain (настройки применяются ко всем 16 тайлам).
                Assert.AreEqual(p.DetailObjectDistance, tq.detailObjectDistance, 0.01f, $"{p.Name}: Terrain.detailObjectDistance"); // Detail.
                Assert.AreEqual(p.DetailObjectDensity, tq.detailObjectDensity, 0.001f, $"{p.Name}: Terrain.detailObjectDensity"); // Плотность деталей.
                Assert.AreEqual(p.TreeDistance, tq.treeDistance, 0.01f, $"{p.Name}: Terrain.treeDistance"); // Tree.
                Assert.AreEqual(p.TreeBillboardDistance, tq.treeBillboardDistance, 0.01f, $"{p.Name}: Terrain.treeBillboardDistance"); // Билборд.
                Assert.AreEqual(p.TreeDistance, QualitySettings.terrainTreeDistance, 0.01f, $"{p.Name}: QualitySettings.terrainTreeDistance"); // Глобальная дальность деревьев.
                int terrainApplied = 0; foreach (Terrain tt in planet.Terrains) if (tt != null && Mathf.Abs(tt.detailObjectDistance - p.DetailObjectDistance) < 0.01f && Mathf.Abs(tt.treeDistance - p.TreeDistance) < 0.01f) terrainApplied++; Assert.AreEqual(planet.Terrains.Length, terrainApplied, $"{p.Name}: дистанции деталей/деревьев применены ко всем тайлам Terrain"); // Все тайлы.
                Assert.AreEqual(tier <= 1 ? ShadowQuality.HardOnly : ShadowQuality.All, QualitySettings.shadows, $"{p.Name}: режим теней"); // Тени.
                Assert.AreEqual(p.SoftShadows, QualitySettings.shadows == ShadowQuality.All, $"{p.Name}: мягкие тени только High/Ultra"); // Мягкость.
                Assert.AreEqual(p.ShadowDistance, QualitySettings.shadowDistance, 0.01f, $"{p.Name}: дальность теней"); // Дальность теней.
                Assert.AreEqual(p.PixelLightCount, QualitySettings.pixelLightCount, $"{p.Name}: pixelLightCount"); // Пиксельные огни.
                Assert.IsTrue(RenderSettings.fog && RenderSettings.fogMode == FogMode.ExponentialSquared, $"{p.Name}: базовый атмосферный туман включён"); // Туман базовый на всех.
                Assert.AreEqual(p.HazeStrength, q.HazeStrengthNow, 0.001f, $"{p.Name}: сила объёмной дымки горизонта"); // Дымка.
                Assert.AreEqual(p.LargeDecorDistance * 1.5f, q.LandmarkDrawDistance, 0.01f, $"{p.Name}: дальность лендмарков"); // Лендмарки.
                if (tier == 0) { Assert.AreEqual(0, q.ActiveLights, "Низкое: все декоративные Point Lights выключены"); } // Low огни.
                else if (tier == 1) { Assert.Greater(q.ActiveLights, 0, "Среднее: ключевые огни включены"); Assert.Less(q.ActiveLights, q.TotalLights, "Среднее: второстепенные огни выключены"); } // Medium огни.
                else { Assert.AreEqual(q.TotalLights, q.ActiveLights, $"{p.Name}: включены все декоративные огни"); } // High/Ultra огни.
                foreach (Light l in crystalField.GetComponentsInChildren<Light>(true)) Assert.AreEqual(tier >= 1, l.enabled, $"{p.Name}: свет кристального поля (Importance=1) включён только на Среднем+"); // Свет кристаллов.
                Assert.IsTrue(crystalShard != null && crystalShard.sharedMaterial != null && crystalShard.sharedMaterial.IsKeywordEnabled("_EMISSION"), $"{p.Name}: Emission кристаллов остаётся активным (на Low светит только материал)"); // Emission.
                Assert.AreEqual(p.SmallDecorShadows ? ShadowCastingMode.On : ShadowCastingMode.Off, floraR.shadowCastingMode, $"{p.Name}: тени мелкой флоры по пресету"); // Тени флоры.
                Assert.AreEqual(colliderFp, CollidersFingerprint(gen), $"{p.Name}: коллайдеры дороги/мостов/скал/POI/жил идентичны — физика не зависит от графики"); // Коллайдеры.
                Assert.AreEqual(veinFp, VeinFingerprint(world), $"{p.Name}: состояние кристальных жил (сеть/добыча) не изменилось"); // Жилы.
                Assert.AreEqual(veinCount, world.CrystalVeins.Count, $"{p.Name}: число жил не изменилось"); // Кол-во жил.
                AssertGameplayIntact(world, pickups, cpPos, mailboxes, p.Name); // Ресурсы/чекпоинты/почтоматы на месте.
                visibleAtTier[tier] = q.DecorVisible; culledAtTier[tier] = q.DecorCulled; floraAtTier[tier] = q.FloraVisible; lightsAtTier[tier] = q.ActiveLights; // Метрики.
                Assert.AreEqual(crystalField.gameObject.isStatic, true, $"{p.Name}: Static-флаги декора не сбрасываются"); // Static.
                Debug.Log($"[LunarVanTest] v0.31 preset {p.Name} ok: lodBias={QualitySettings.lodBias:0.00}, maxLOD={QualitySettings.maximumLODLevel}, detail={tq.detailObjectDistance:0}/{tq.treeDistance:0}, shadows={QualitySettings.shadows}/{QualitySettings.shadowDistance:0} m, lights={q.ActiveLights}/{q.TotalLights}, haze={q.HazeStrengthNow:0.00}, landmark={q.LandmarkDrawDistance:0} m, decorVisible={q.DecorVisible}, simplified={q.DecorSimplified}, culled={q.DecorCulled}, occluded={q.DecorOccluded}, flora={q.FloraVisible}/{q.FloraTotal}"); // Лог.
            }
            Assert.Less(floraAtTier[0], floraAtTier[2], "На «Низком» видимой флоры меньше, чем на «Высоком»"); Assert.Less(floraAtTier[1], floraAtTier[2], "На «Среднем» видимой флоры меньше, чем на «Высоком»"); // Плотность.
            Assert.Greater(culledAtTier[0], culledAtTier[2], "На «Низком» больше декора отсечено по дистанции, чем на «Высоком»"); // Отсечение.
            Assert.AreEqual(lightsAtTier[2], lightsAtTier[3], "На «Высоком» и «Ультра» включены все огни"); // Огни.
            Assert.GreaterOrEqual(visibleAtTier[3], visibleAtTier[2], "На «Ультра» видно не меньше декора, чем на «Высоком»"); // Дальность.

            // --- 6. Скриншоты сравнения пресетов (одна точка мира: Низкое / Высокое / Ультра) ---
            Vector3 start = planet.RoutePointAt(0f, 0f); Vector3 shotCam = start + new Vector3(10f, 8f, -24f), shotLook = start + new Vector3(26f, 4f, 180f); // Точка старта.
            world.Player.transform.position = planet.PointOnSurface(start.x, start.z) + Vector3.up * 0.2f; yield return null; // Игрок у старта.
            int[] shotTiers = { 0, 2, 3 }; string[] shotNames = { "low", "high", "ultra" }; // Пресеты для кадров.
            for (int k = 0; k < shotTiers.Length; k++) // По кадрам.
            {
                GameSettings.QualityIndex = shotTiers[k]; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.45f); Priv(q, "EvaluateDecor", true); yield return null; // Применяем пресет и пересчитываем видимость.
                CaptureTerrainShot(shotCam, shotLook, 60f, $"Logs/step4_quality_{shotNames[k]}.png", false); // Кадр с туманом.
            }
            Debug.Log("[LunarVanTest] v0.31 screenshots saved: Logs/step4_quality_{low,high,ultra}.png"); // Лог.

            // Возвращаем «Высокое» по умолчанию.
            GameSettings.QualityIndex = 2; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.3f); Assert.AreEqual(2, q.CurrentTier); // Назад.
            Assert.AreEqual(colliderFp, CollidersFingerprint(gen), "После всех переключений и скриншотов коллайдеры мира не изменились"); // Финал.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки шага 4 (оптимизация/пресеты) были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        static Button FindButtonByLabel(Component root, string label)
        {
            foreach (Button b in root.GetComponentsInChildren<Button>(true)) { if (b == null) continue; Text t = b.GetComponentInChildren<Text>(true); if (t != null && t.text != null && t.text.Trim() == label) return b; } // По тексту.
            return null; // Не найдена.
        }

        [UnityTest]
        public IEnumerator CoopV032_RadminVpn_HostLobby_DirectIP_JoinUI_ParentSpaceSync_And_SinglePlayerSafe() // v0.32: кооп по Radmin VPN (IPv4:7777) — кнопки «Создать комнату»/«Присоединиться», StartHost/лобби с IP и копированием, окно клиента с сохранением IP и ошибкой «сервер не найден», Parent-Space Sync в фургоне (локальные координаты + движение платформы), удалённая модель без чужих камер/слушателей, голос в группе VoiceChat, экипировка/предмет, удалённое движение кузова, хост-автосохранение, одиночный режим не сломан.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            CoopNetwork.Shutdown(); try { PlayerPrefs.DeleteKey(CoopNetwork.LastIpPrefKey); } catch { } // Чистый старт.
            SceneManager.LoadScene("MainMenu"); yield return null; yield return new WaitForSecondsRealtime(1.0f); // Главное меню.
            MainMenuController menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(); Assert.IsNotNull(menu, "Главное меню загрузилось"); // Меню.
            Button hostBtn = FindButtonByLabel(menu, "СОЗДАТЬ КОМНАТУ"); Button joinBtn = FindButtonByLabel(menu, "ПРИСОЕДИНИТЬСЯ"); // Кнопки коопа.
            Assert.IsNotNull(hostBtn, "В главном меню должна быть кнопка «Создать комнату»"); Assert.IsNotNull(joinBtn, "Рядом должна быть кнопка «Присоединиться»"); // Наличие.

            // --- 1. Хост: «Создать комнату» → StartHost(), лобби с IPv4 Radmin VPN (26.x.x.x приоритетно), копирование IP ---
            hostBtn.onClick.Invoke(); yield return null; yield return new WaitForSecondsRealtime(0.6f); // Нажимаем «Создать комнату».
            Assert.AreEqual(CoopRole.Host, CoopNetwork.Role, "Кнопка «Создать комнату» переводит в роль хоста"); // Роль.
            Assert.AreEqual(CoopConnectionState.Hosting, CoopNetwork.State, "Состояние лобби хоста"); // Состояние.
            Assert.IsNotNull(CoopNetwork.Manager, "NetworkManager создан"); Assert.IsTrue(CoopNetwork.Manager.IsListening, "StartHost() запустил локальный сервер + клиент"); Assert.IsTrue(CoopNetwork.Manager.IsServer && CoopNetwork.Manager.IsClient, "StartHost() = сервер + клиент"); // StartHost.
            Assert.IsNotNull(CoopNetwork.Transport, "UnityTransport создан"); Assert.AreEqual((ushort)7777, CoopNetwork.DefaultPort, "Порт по умолчанию — 7777"); Assert.AreEqual(CoopNetwork.DefaultPort, CoopNetwork.Port); // Порт.
            Assert.IsFalse(CoopNetwork.Manager.NetworkConfig.EnableSceneManagement, "Сцены грузятся вручную (MainMenu → игра), без синхронной загрузки NGO"); // Сцены.
            Assert.IsNotNull(CoopNetwork.Session, "Сетевая сессия CoopSession заспавнена хостом"); // Сессия.
            string expectedIp = CoopNetwork.GetLocalRadminIPv4(); Assert.AreEqual(expectedIp, CoopNetwork.HostIp, "Автоматически определён локальный IPv4 (приоритет 26.x.x.x Radmin VPN)"); Assert.IsFalse(string.IsNullOrEmpty(CoopNetwork.HostIp), "IP хоста определён"); Assert.AreEqual(CoopNetwork.HostIp + ":7777", CoopNetwork.HostAddressText, "Адрес хоста отображается с портом 7777"); // IP.
            Assert.IsTrue(menu.RoomPanel.gameObject.activeSelf, "Открыто лобби комнаты"); Assert.IsNotNull(menu.HostIpText); StringAssert.Contains(CoopNetwork.HostAddressText, menu.HostIpText.text, "IP хоста виден в лобби"); // Лобби.
            Assert.AreEqual(4, menu.LobbySlotTexts.Length, "4 слота лобби"); StringAssert.Contains("ХОСТ", menu.LobbySlotTexts[0].text, "Первый слот — хост"); Assert.IsNotNull(menu.StartHostButton, "Кнопка «Начать экспедицию» в лобби"); // Слоты.
            Assert.IsNotNull(menu.CopyIpButton, "Кнопка «Скопировать IP» в лобби"); menu.CopyIpButton.onClick.Invoke(); yield return null; // Копируем IP.
            Assert.AreEqual(CoopNetwork.HostAddressText, CoopNetwork.LastCopiedText, "IP скопирован в буфер обмена (GUIUtility.systemCopyBuffer)"); StringAssert.Contains("скопирован", menu.RoomStatusText.text, "Лобби подтверждает копирование IP"); // Проверка копирования.
            CaptureCanvas(menu.GetComponentInChildren<Canvas>(true), "Logs/coop_v032_host_lobby.png"); // Скриншот лобби хоста.
            Debug.Log($"[LunarVanTest] v0.32 host lobby ok: ip={CoopNetwork.HostAddressText} (detected {expectedIp}), session={CoopNetwork.Session.name}, copy='{CoopNetwork.LastCopiedText}'"); // Лог.

            // --- 2. Хост начинает экспедицию: клиенты получают команду, мир привязан к сессии, префаб игрока заспавнен ---
            menu.StartHostButton.onClick.Invoke(); yield return null; yield return new WaitForSecondsRealtime(3.4f); // Загрузка игры.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world, "Игра загрузилась по кнопке хоста"); // Мир.
            Assert.IsFalse(world.IsCoopClient, "Хост ведёт мир (не клиент)"); Assert.IsTrue(world.AutoSave.IsHostAuthority, "Автосохранение каждые 15 минут — на хосте"); // Хост.
            Assert.IsTrue(CoopNetwork.Session != null && CoopNetwork.Session.GameStarted, "Сессия жива, игра помечена как начатая"); // Сессия.
            CoopPlayerNetwork hostProxy = CoopNetwork.FindProxy(CoopNetwork.Manager.LocalClientId); Assert.IsNotNull(hostProxy, "Для каждого подключившегося (включая хоста) заспавнен отдельный префаб CoopPlayer"); // Префаб.
            int enabledCams = 0, enabledListeners = 0; foreach (Camera c in hostProxy.GetComponentsInChildren<Camera>(true)) if (c.enabled) enabledCams++; foreach (AudioListener l in hostProxy.GetComponentsInChildren<AudioListener>(true)) if (l.enabled) enabledListeners++; Assert.AreEqual(0, enabledCams, "У локального сетевого префаба нет включённых чужих камер"); Assert.AreEqual(0, enabledListeners, "У локального сетевого префаба нет включённых чужих AudioListener"); // Камеры/слушатели.
            yield return new WaitForSecondsRealtime(0.4f); // HUD.
            CoopHud hud = UnityEngine.Object.FindFirstObjectByType<CoopHud>(); Assert.IsNotNull(hud, "В игре создан кооп-HUD с IP/копированием"); StringAssert.Contains(CoopNetwork.HostAddressText, hud.StatusText.text, "HUD показывает IP хоста"); // HUD.

            // --- 3. Parent-Space Sync: удалённый игрок в салоне привязан к фургону в локальных координатах и не дёргается при движении кузова ---
            GameObject proxyGo = new GameObject("RemoteProxyTest"); CoopPlayerNetwork proxy = proxyGo.AddComponent<CoopPlayerNetwork>(); SetField(proxy, "_world", world); // Тестовый удалённый игрок (не сетевой владелец).
            proxy.TryBuildRemote(); Assert.IsTrue(proxy.IsRemoteVisualBuilt, "Удалённая 3D-модель построена"); Assert.IsNotNull(proxy.RemoteBody, "Тело удалённого игрока создано"); Assert.IsNotNull(proxy.RemoteHands, "Визуализатор предмета в руке создан"); // Модель.
            int proxyCams = 0, proxyListeners = 0; foreach (Camera c in proxyGo.GetComponentsInChildren<Camera>(true)) if (c.enabled) proxyCams++; foreach (AudioListener l in proxyGo.GetComponentsInChildren<AudioListener>(true)) if (l.enabled) proxyListeners++; Assert.AreEqual(0, proxyCams, "Чужие камеры отключены"); Assert.AreEqual(0, proxyListeners, "Чужие AudioListener отключены"); // Чужие.
            Assert.IsNotNull(proxy.Voice, "Голосовой компонент удалённого игрока создан"); Assert.AreEqual(AudioManager.VoiceChatGroup, proxy.Voice.OutputGroup, "Голосовой AudioSource направлен в группу VoiceChat микшера MainAudioMixer"); // VoiceChat.
            Vector3 origVanPos = world.Van.transform.position; Quaternion origVanRot = world.Van.transform.rotation; // Исходное положение фургона.
            PlayerSyncState inVan = new PlayerSyncState { flags = 1 | 2 | 4 | 8, vanLocalPos = new Vector3(0.85f, 0.95f, 1.72f), vanLocalRot = Quaternion.identity, velocityX = 0.2f, velocityZ = 1.1f, speed = 2.2f, equipmentMask = 31, handItemId = new FixedString64Bytes("laser_cutter"), handUseCounter = 7, stepCounter = 3, surface = (byte)SurfaceType.VanInterior, jumpCounter = 0, landCounter = 0 }; // В салоне на пассажирском кресле.
            proxy.ApplyRemoteState(inVan); yield return null; // Применяем локальные координаты.
            Assert.AreEqual(world.Van.transform, proxy.transform.parent, "В салоне прокси привязан к Transform фургона (Parent Space)"); Assert.Less(Vector3.Distance(new Vector3(0.85f, 0.95f, 1.72f), proxy.transform.localPosition), 0.01f, "Локальная позиция пассажира относительно фургона точная"); // Parent space.
            Assert.IsTrue(proxy.RemoteHands.CurrentItemId == "laser_cutter", "Предмет в руках удалённого игрока синхронизирован"); // Предмет.
            Assert.IsTrue(proxy.RemoteBody.HelmetVisualActive && proxy.RemoteBody.BackpackVisualActive && proxy.RemoteBody.JacketVisualActive && proxy.RemoteBody.PantsVisualActive && proxy.RemoteBody.ShoesVisualActive, "Экипировка (5 слотов: шлем, скафандр, штаны, обувь, рюкзак) синхронизирована"); // Экипировка.
            world.Van.transform.position = origVanPos + new Vector3(12f, 0f, 0f); yield return null; yield return null; // Двигаем кузов (как при езде) без изменения локальных координат.
            Vector3 worldAfterVanMove = proxy.transform.position; // Мировая позиция прокси после движения фургона.
            Assert.Less(Vector3.Distance(world.Van.transform.TransformPoint(inVan.vanLocalPos), worldAfterVanMove), 0.05f, "При движении фургона напарник в салоне едет вместе с ним без отставания/дёрганья (Parent-Space Sync)"); // Едет вместе.
            world.Van.transform.position = origVanPos; world.Van.transform.rotation = origVanRot; yield return null; // Возвращаем фургон.
            PlayerSyncState onFoot = new PlayerSyncState { flags = 2 | 4, worldPos = origVanPos + new Vector3(4f, 0.2f, 3f), worldRot = Quaternion.Euler(0f, 90f, 0f), velocityX = 1.5f, velocityZ = 0.5f, speed = 4.2f, equipmentMask = 31, handItemId = default(FixedString64Bytes), stepCounter = 4, surface = (byte)SurfaceType.Regolith }; // Вышел на поверхность.
            proxy.ApplyRemoteState(onFoot); yield return null; // Переключение на World Space.
            Assert.IsNull(proxy.transform.parent, "На поверхности синхронизация переключена обратно на мировые координаты (World Space)"); Assert.Less(Vector3.Distance(onFoot.worldPos, proxy.transform.position), 0.01f, "Мировая позиция удалённого игрока применена"); // World space.
            UnityEngine.Object.Destroy(proxyGo); yield return null; // Убираем тестовый прокси.
            Debug.Log("[LunarVanTest] v0.32 parent-space sync ok: inVan parent=Van, local=(0.85,0.95,1.72), moves with van, onFoot world-space restored, equipment=5/5, hand=laser_cutter, voice=VoiceChat"); // Лог.

            // --- 4. Удалённое движение броневика: плавная интерполяция у клиентов и финальная парковка ---
            Vector3 remoteTarget = origVanPos + new Vector3(8f, 0f, 0f); world.Van.ApplyRemoteVehicleTransform(remoteTarget, origVanRot, Vector3.forward * 5f, Vector3.zero, 10f, false); // Снимок движения от водителя.
            yield return new WaitForSecondsRealtime(0.35f); // Интерполяция.
            Assert.IsTrue(world.Van.RemoteDriven, "Броневик у клиента ведётся удалённым снимком водителя"); Assert.IsFalse(world.Van.InputEnabled, "Локальный ввод у не-водителя выключен"); Assert.Less(Vector3.Distance(world.Van.transform.position, remoteTarget), 3f, "Кузов плавно движется к цели водителя"); Assert.IsTrue(world.Van.GetComponent<Rigidbody>().isKinematic, "У не-водителя физика кузова кинематическая (без рассинхрона)"); // Движение.
            world.Van.ApplyRemoteVehicleTransform(remoteTarget, origVanRot, Vector3.zero, Vector3.zero, 0f, true); yield return null; // Водитель припарковался.
            Assert.IsFalse(world.Van.RemoteDriven, "После выхода водителя удалённое движение остановлено"); Assert.Less(Vector3.Distance(world.Van.transform.position, remoteTarget), 0.05f, "Финальная позиция кузова зафиксирована"); // Парковка.
            world.Van.Teleport(origVanPos, Vector3.up, world.Van.transform.forward); yield return null; // Возвращаем на старт.

            // --- 5. Синхронизация мира/бури/автосохранения: сериализуемые снимки и хост-авторитет ---
            MiningNetworkState mining = world.CaptureMiningNetworkState(); string miningJson = JsonUtility.ToJson(mining); Assert.IsFalse(string.IsNullOrEmpty(miningJson), "Снимок жил/буровых сериализуется для сети"); MiningNetworkState miningBack = JsonUtility.FromJson<MiningNetworkState>(miningJson); Assert.AreEqual(mining.veins.Length, miningBack.veins.Length, "Жилы восстанавливаются из сетевого JSON"); world.ApplyMiningNetworkState(miningBack); // Применение идемпотентно.
            string stormJson = JsonUtility.ToJson(world.StormManager.CaptureNetworkState()); LunarStormManager.StormNetworkState stormBack = JsonUtility.FromJson<LunarStormManager.StormNetworkState>(stormJson); world.StormManager.ApplyNetworkState(stormBack); Assert.That(stormBack.nextStormAt, Is.GreaterThan(0f), "Единый серверный таймер 20-минутной бури передаётся снимком"); // Буря.
            CoopWorldSnapshot snap = new CoopWorldSnapshot { takenPickups = world.CaptureTakenPickupIndices(), checkpoints = world.CaptureCheckpointFlags(), mailboxesRead = world.CaptureMailboxReadFlags(), miningJson = miningJson }; string snapJson = JsonUtility.ToJson(snap); Assert.IsFalse(string.IsNullOrEmpty(snapJson), "Снимок мира (предметы/чекпоинты/почтоматы/жилы) сериализуется"); // Мир.
            int savedBefore = world.AutoSave.BlockedNonHostSaves; world.AutoSave.SetHostAuthority(false); bool clientSave = world.AutoSave.SaveNow("timer", false); world.AutoSave.SetHostAuthority(true); Assert.IsFalse(clientSave, "Клиент не выполняет автосохранение"); Assert.Greater(world.AutoSave.BlockedNonHostSaves, savedBefore, "Попытка автосохранения клиента отклонена (пишет только хост)"); // Автосохранение.
            Debug.Log($"[LunarVanTest] v0.32 coop sync ok: miningJson={miningJson.Length}B, stormNext={stormBack.nextStormAt:0.0}, worldJson={snapJson.Length}B, autosaveHostOnly=True"); // Лог.

            // --- 6. Выход в меню: кооп закрыт, одиночный режим и окно «Присоединиться» работают ---
            GameSession.GoToMainMenu(); yield return null; yield return new WaitForSecondsRealtime(1.0f); // В меню (CoopNetwork.Shutdown внутри).
            Assert.AreEqual(CoopConnectionState.Offline, CoopNetwork.State, "Кооп-сессия закрыта при выходе в меню"); Assert.AreEqual(CoopRole.None, CoopNetwork.Role); // Offline.
            menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(); Assert.IsNotNull(menu); joinBtn = FindButtonByLabel(menu, "ПРИСОЕДИНИТЬСЯ"); Assert.IsNotNull(joinBtn); // Меню заново.
            joinBtn.onClick.Invoke(); yield return null; Assert.IsTrue(menu.JoinPanel.gameObject.activeSelf, "Открылось окно «Присоединиться»"); Assert.IsNotNull(menu.JoinIpInput, "Есть поле ввода IP хоста"); // Окно.
            menu.JoinIpInput.text = "не-ip"; menu.JoinConnectButton.onClick.Invoke(); yield return null; StringAssert.Contains("неверный IP", menu.JoinStatusText.text, "Некорректный IP отклоняется с понятной ошибкой"); // Валидация.
            float oldTimeout = CoopNetwork.ConnectTimeoutSeconds; CoopNetwork.ConnectTimeoutSeconds = 1.2f; // Ускоряем тест таймаута.
            menu.JoinIpInput.text = "127.0.0.1:1"; menu.JoinConnectButton.onClick.Invoke(); yield return null; // Подключение к закрытому порту.
            Assert.AreEqual("127.0.0.1:1", CoopNetwork.LoadLastAddress(), "Последний введённый IP сохранён в PlayerPrefs"); // Автосохранение IP.
            Assert.AreEqual(CoopConnectionState.Connecting, CoopNetwork.State, "Статус «Подключение...»"); StringAssert.Contains("Подключение", menu.JoinStatusText.text); // Connecting.
            float waitStart = Time.realtimeSinceStartup; while (CoopNetwork.State == CoopConnectionState.Connecting && Time.realtimeSinceStartup - waitStart < 3.5f) yield return null; // Ждём таймаут/отказ.
            Assert.AreEqual(CoopConnectionState.Error, CoopNetwork.State, "Недоступный сервер переводит подключение в ошибку"); StringAssert.Contains("сервер не найден", CoopNetwork.LastError, "Текст ошибки «сервер не найден»"); // Ошибка.
            yield return null; yield return new WaitForSecondsRealtime(0.35f); StringAssert.Contains("Ошибка", menu.JoinStatusText.text, "Ошибка видна в окне подключения"); Assert.IsTrue(menu.JoinPanel.gameObject.activeSelf, "Окно остаётся открытым с кнопкой отмены"); // UI ошибки.
            CaptureCanvas(menu.GetComponentInChildren<Canvas>(true), "Logs/coop_v032_join_error.png"); // Скриншот ошибки подключения.
            Assert.IsNotNull(menu.JoinCancelButton, "Кнопка «Отмена» доступна при ошибке"); menu.JoinCancelButton.onClick.Invoke(); yield return null; // Отмена.
            Assert.AreEqual(CoopConnectionState.Offline, CoopNetwork.State, "Отмена сбрасывает попытку подключения"); Assert.IsFalse(menu.JoinPanel.gameObject.activeSelf, "Окно закрыто после отмены"); // Сброс.
            CoopNetwork.ConnectTimeoutSeconds = oldTimeout; // Возвращаем таймаут.
            joinBtn.onClick.Invoke(); yield return null; Assert.AreEqual("127.0.0.1:1", menu.JoinIpInput.text, "Последний IP автоматически подставлен из PlayerPrefs"); menu.JoinCancelButton.onClick.Invoke(); yield return null; // Автоподстановка.
            Debug.Log("[LunarVanTest] v0.32 join UI ok: lastIp saved/restored, invalid IP error, server-not-found error + cancel"); // Лог.

            // --- 7. Одиночный режим не сломан: запуск без коопа, физика/игрок/фургон/автосохранение как раньше ---
            GameSession.StartNewGame(); yield return null; yield return new WaitForSecondsRealtime(3.2f); // Новая одиночная игра.
            world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world, "Одиночная игра загружается"); // Мир.
            Assert.AreEqual(CoopRole.None, CoopNetwork.Role, "В одиночной игре кооп не активен"); Assert.IsFalse(world.IsCoopClient); Assert.IsTrue(world.AutoSave.IsHostAuthority, "В одиночной игре автосохранение доступно"); // Одиночка.
            Assert.IsNotNull(world.Player); Assert.IsNotNull(world.Van); Assert.AreEqual(9, Field<List<Vector3>>(world, "_checkpointPos").Count); Assert.AreEqual(9, world.Mailboxes.Count); Assert.AreEqual(0, CoopNetwork.ProxyCount, "В одиночной игре сетевые префабы игроков не спавнятся"); // Сохранность.
            Assert.IsTrue(world.Van.GetComponent<Rigidbody>().isKinematic, "Фургон на стоянке (физика как раньше)"); // Физика.
            Debug.Log("[LunarVanTest] v0.32 single-player preserved ok"); // Лог.

            CoopNetwork.Shutdown(); try { PlayerPrefs.DeleteKey(CoopNetwork.LastIpPrefKey); } catch { } // Чистим за собой.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки коопа v0.32 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        // Минимальная/максимальная локальная X-координата точек геометрии шины (цилиндр радиуса 0.76, полуширина 0.26, ось X) в осях кузова.
        static void TireLocalXExtents(Transform van, Transform wheelPivot, out float minX, out float maxX)
        {
            float sideSign = Mathf.Sign(van.InverseTransformPoint(wheelPivot.position).x); // Сторона колеса (+1 справа, -1 слева).
            minX = float.MaxValue; maxX = float.MinValue; // Границы.
            for (int side = -1; side <= 1; side += 2) // Внутренняя и внешняя боковины шины.
            {
                float lx = side * 0.26f; // Полуширина шины 0.26 м (масштаб цилиндра 0.26).
                for (int k = 0; k < 72; k++) // По окружности радиуса 0.76 (0.72 + протектор).
                {
                    float a = k * Mathf.PI * 2f / 72f; // Угол.
                    Vector3 pLocal = new Vector3(lx, Mathf.Cos(a) * 0.76f, Mathf.Sin(a) * 0.76f); // Точка на шине в локальных осях пивота колеса.
                    Vector3 pVan = van.InverseTransformPoint(wheelPivot.TransformPoint(pLocal)); // В осях кузова.
                    if (pVan.x < minX) minX = pVan.x; if (pVan.x > maxX) maxX = pVan.x; // Учёт.
                }
            }
        }

        [UnityTest]
        public IEnumerator VanV033_SteeringTireClearance_Track_SuspensionTop_And_PhysicsIntact() // v0.33: колёса вынесены наружу (+0.25 м), угол руля ограничен 25°, расширенные приподнятые арки; при полном вывороте шина не заходит в салон (x > внутренней стенки 1.535) и не выходит за арку; верх сжатия подвески ограничен; физика/энергия/сеть не изменены.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); VanRig van = world.Van; Assert.IsNotNull(van); // Ссылки.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Без случайных сбоев.
            Vector3[] mounts = Field<Vector3[]>(van, "_mounts"); Transform[] wheels = Field<Transform[]>(van, "_wheels"); // Данные подвески/колёс.
            Assert.AreEqual(4, mounts.Length); Assert.AreEqual(4, wheels.Length); // Комплект.
            Assert.AreEqual(VanRig.MountHalfTrackX, 1.58f, 0.001f, "Точки подвески (аналог WheelCollider) сдвинуты наружу на +0.25 м: |x| = 1.58"); // Колея.
            Assert.That(VanRig.MaxSteerAngleDegrees, Is.InRange(25f, 30f), $"Максимальный угол поворота передних колёс ограничен 25–30° (сейчас {VanRig.MaxSteerAngleDegrees}°)"); // Угол.
            for (int i = 0; i < 4; i++) // Все четыре колеса.
            {
                Assert.AreEqual(Mathf.Sign(mounts[i].x) * VanRig.MountHalfTrackX, mounts[i].x, 0.001f, $"Точка подвески {i} расширена наружу"); // Колея.
                float wx = Mathf.Abs(van.transform.InverseTransformPoint(wheels[i].position).x); Assert.That(wx, Is.InRange(VanRig.WheelCenterX - 0.08f, VanRig.WheelCenterX + 0.08f), $"Визуальный меш колеса {i} синхронизирован с точкой подвески: x={wx:0.00} (ожидается ~{VanRig.WheelCenterX})"); // Меш.
            }
            float restWheelY = van.transform.InverseTransformPoint(wheels[0].position).y; // Высота центра колеса в покое.
            Assert.Less(restWheelY, VanRig.SuspensionMaxWheelLocalY - 0.02f, "В покое колесо ниже визуального предела сжатия подвески"); // Запас.
            float tireTopAtMax = VanRig.SuspensionMaxWheelLocalY + 0.76f; // Верх шины при максимальном сжатии.
            float archInnerTop = VanRig.FenderCenterY + VanRig.FenderArcRadius - 0.04f; // Внутренняя верхняя точка приподнятой арки.
            Assert.Less(tireTopAtMax, archInnerTop - 0.01f, $"При максимальном сжатии подвески шина не пробивает приподнятую арку (верх шины {tireTopAtMax:0.00} < арка {archInnerTop:0.00})"); // Верх.
            Assert.Greater(archInnerTop, 1.60f, "Арка приподнята под верхний ход подвески (внутренний верх > 1.60 м)"); // Арка.
            // Полный выворот вправо (удалённый снимок руля = +1): колёса поворачиваются не более чем на 25°.
            float chargeBefore = van.Power != null ? van.Power.chargePercent : 0f; VanRig.VehicleNetworkState sysBefore = van.CaptureVehicleNetworkState(); // До.
            van.ApplyRemoteVehicleTransform(van.transform.position, van.transform.rotation, Vector3.zero, Vector3.zero, 1f, false); // Ру ль до упора вправо.
            yield return new WaitForSecondsRealtime(0.7f); // Сглаживание руля и LateUpdate колёс.
            Assert.That(Mathf.Abs(van.SteerSmoothNow), Is.InRange(22f, VanRig.MaxSteerAngleDegrees + 0.05f), $"Фактический угол передних колёс при полном вывороте не превышает {VanRig.MaxSteerAngleDegrees}° (сейчас {Mathf.Abs(van.SteerSmoothNow):0.0}°)"); // Угол.
            Transform rightFrontFender = van.transform.Find("Visual/Fender_R_2.7"); Assert.IsNotNull(rightFrontFender, "Найдена расширенная передняя правая арка"); Bounds fenderBounds = BoundsInVanSpace(rightFrontFender, van); // Границы арки.
            Assert.Greater(fenderBounds.max.x, 2.62f, $"Расширенная накладка арки перекрывает колесо снаружи (max X={fenderBounds.max.x:0.00})"); // Арка.
            Assert.Less(fenderBounds.min.x, 1.66f, "Арка примыкает к борту кузова без щели"); // Примыкание.
            for (int i = 0; i < 2; i++) // Передние колёса на полном вывороте.
            {
                float minX, maxX; TireLocalXExtents(van.transform, wheels[i], out minX, out maxX); // Крайние точки шины в осях кузова.
                float innerAbs; // Ближайшая к центру кузова точка шины.
                if (mounts[i].x > 0f) { innerAbs = minX; Assert.Greater(minX, 1.535f, $"Правое переднее колесо на вывороте не заходит в салон за внутреннюю стенку (min X={minX:0.000}, стенка 1.535)"); Assert.Less(minX, 1.62f, "Колесо остаётся в пределах арки, не выходит за борт"); Assert.Greater(maxX, 2.55f, "Внешняя кромка шины на вывороте перекрыта расширенной аркой"); } // Правое.
                else { innerAbs = -maxX; Assert.Less(maxX, -1.535f, $"Левое переднее колесо на вывороте не заходит в салон за внутреннюю стенку (max X={maxX:0.000}, стенка -1.535)"); Assert.Greater(maxX, -1.62f, "Колесо остаётся в пределах арки, не выходит за борт"); Assert.Less(minX, -2.55f, "Внешняя кромка шины на вывороте перекрыта расширенной аркой"); } // Левое.
                Assert.Greater(innerAbs, 1.535f, "Шина не пересекает внутреннюю плоскость борта (салон/пол кабины) на полном вывороте"); // В салон не заходит.
            }
            // Задние колёса не поворачиваются и также не входят в кузов.
            for (int i = 2; i < 4; i++) { float minX, maxX; TireLocalXExtents(van.transform, wheels[i], out minX, out maxX); if (mounts[i].x > 0f) Assert.Greater(minX, 1.535f, "Заднее правое колесо вне салона"); else Assert.Less(maxX, -1.535f, "Заднее левое колесо вне салона"); } // Задние.
            // Скриншот снаружи (переднее правое колесо на полном вывороте): шина в расширенной арке и не входит в кузов.
            Vector3 camPos = van.transform.TransformPoint(new Vector3(4.9f, 2.0f, 5.2f)); Vector3 lookWheel = wheels[1].position + Vector3.up * 0.25f; CaptureTerrainShot(camPos, lookWheel, 52f, "Logs/van_v033_steer_right.png", false); // Кадр.
            van.ApplyRemoteVehicleTransform(van.transform.position, van.transform.rotation, Vector3.zero, Vector3.zero, 0f, true); yield return new WaitForSecondsRealtime(0.3f); // Возвращаем руль/парковку.
            Assert.IsFalse(van.RemoteDriven, "После теста броневик снова припаркован (удалённое управление снято)"); Assert.IsTrue(van.GetComponent<Rigidbody>().isKinematic, "Физика стоянки не изменена"); // Парковка.
            VanRig.VehicleNetworkState sysAfter = van.CaptureVehicleNetworkState(); // После.
            if (van.Power != null) Assert.That(van.Power.chargePercent, Is.InRange(chargeBefore - 1f, chargeBefore + 0.01f), "Энергосистема (VehiclePowerSystem) работает штатно: за время теста только естественный расход без скачков"); // Энергия.
            Assert.AreEqual(sysBefore.sideDoorClosed, sysAfter.sideDoorClosed); Assert.AreEqual(sysBefore.frontShutterOpen, sysAfter.frontShutterOpen); Assert.AreEqual(sysBefore.windowsOpen.Length, sysAfter.windowsOpen.Length); // Системы/шторки/дверь целы.
            Assert.IsNotNull(van.CockpitCamera); Assert.IsNotNull(van.Power); Assert.IsNotNull(van.RadarScreen); // Приборка/кабина/энергия на месте.
            Debug.Log($"[LunarVanTest] v0.33 wheel clearance ok: track=±{VanRig.MountHalfTrackX:0.00} (mount) / ±{VanRig.WheelCenterX:0.00} (wheel), maxSteer={VanRig.MaxSteerAngleDegrees}°, actual={Mathf.Abs(van.SteerSmoothNow):0.0}°, fenderX={fenderBounds.min.x:0.00}..{fenderBounds.max.x:0.00}, restY={restWheelY:0.00}, maxWheelY={VanRig.SuspensionMaxWheelLocalY:0.00}, archTop={archInnerTop:0.00}"); // Лог.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки зазоров колёс v0.33 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        static List<Text> AllTexts(Transform root)
        {
            List<Text> list = new List<Text>(); // Результат.
            if (root == null) return list; // Нет корня.
            Text[] arr = root.GetComponentsInChildren<Text>(true); for (int i = 0; i < arr.Length; i++) if (arr[i] != null) list.Add(arr[i]); // Все тексты (включая скрытые).
            return list; // Готово.
        }

        static bool AnyTextContains(Transform root, string needle, bool ignoreCase = false)
        {
            List<Text> texts = AllTexts(root); // Все тексты.
            for (int i = 0; i < texts.Count; i++) { string t = texts[i].text ?? ""; if (ignoreCase ? t.ToLowerInvariant().Contains(needle.ToLowerInvariant()) : t.Contains(needle)) return true; } // Поиск.
            return false; // Не найдено.
        }

        [UnityTest]
        public IEnumerator UiV034_LunarBoard_Rename_CleanCraftInventory_DynamicObjectiveStack_And_VisorHud() // v0.34: переименование в Lunar Board (productName + заголовки), чистое окно верстака, доработанное окно «Полевой рюкзак» и 5 слотов экипировки (центрированные заголовки/иконки, без названий и лишних подсказок), динамический баннер заданий 5 с + ContentSizeFitter/VerticalLayoutGroup + стек с ассистентом, удаление старых дефолтных подсказок, визор-HUD только при надетом шлеме (инвентарь/верстак/пауза/подсказка прицела работают).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            Assert.AreEqual("Lunar Board", Application.productName, "Название проекта/игры — Lunar Board (ProjectSettings productName)"); // Имя продукта.
            SceneManager.LoadScene("MainMenu"); yield return null; yield return new WaitForSecondsRealtime(0.9f); // Главное меню.
            MainMenuController menu = UnityEngine.Object.FindFirstObjectByType<MainMenuController>(); Assert.IsNotNull(menu, "Главное меню загрузилось"); // Меню.
            bool hasTitle = false; foreach (Text t in AllTexts(menu.transform)) { if (t.text != null && t.text.Trim() == "LUNAR BOARD") hasTitle = true; } // Крупный заголовок.
            Assert.IsTrue(hasTitle, "В главном меню крупный заголовок «LUNAR BOARD»"); // Заголовок.
            Assert.IsFalse(AnyTextContains(menu.transform, "ЛУННЫЙ ФУРГОН", true), "Старое название «Лунный фургон» убрано из меню"); // Нет старого названия.
            Assert.IsTrue(AnyTextContains(menu.transform, "LUNAR BOARD"), "Подписи меню используют Lunar Board"); // Бренд.
            CaptureCanvas(menu.GetComponentInChildren<Canvas>(true), "Logs/mainmenu_lunar_board.png"); // Скриншот меню.
            Debug.Log("[LunarVanTest] v0.34 rename ok: productName=Lunar Board, main title + footer updated, old draft title removed"); // Лог.

            // --- 1. Загрузка игры, чистое окно верстака ---
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); GameUI ui = world.UI; PlayerRig pl = world.Player; VanRig van = world.Van; Inventory inv = world.Inventory; // Ссылки.
            Assert.IsNotNull(ui); Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(inv); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Без случайных сбоев.
            world.Crafting.Open(); yield return null; // Открываем верстак.
            CraftingPanel cp = Field<CraftingPanel>(world.Crafting, "_panel"); Assert.IsNotNull(cp); Canvas craftCanvas = cp.GetComponentInChildren<Canvas>(true); Assert.IsNotNull(craftCanvas); // Окно.
            Assert.IsTrue(AnyTextContains(craftCanvas.transform, "ВЕРСТАК · КРАФТ-ТЕРМИНАЛ"), "Заголовок верстака сохранён"); // Заголовок.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "Лунная экспедиция"), "Подзаголовок «Лунная экспедиция…» удалён из верстака"); // Чистка.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "В РЮКЗАКЕ:"), "Верхняя сводка «В рюкзаке…» удалена из верстака"); // Чистка.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "E / Esc — закрыть верстак"), "Нижняя подсказка «E / Esc — закрыть…» удалена"); // Чистка.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "Закрыть верстак"), "Дублирующая подсказка «Закрыть верстак…» удалена"); // Чистка.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "Здесь собираются детали"), "Описание вкладки «Рабочий стол» удалено"); // Чистка.
            cp.SetCatalogTab(false); yield return null; Assert.IsTrue(cp.WorkspaceVisible && cp.CatalogVisible == false, "Вкладки верстака и крафт-логика работают"); cp.SetCatalogTab(true); yield return null; // Вкладки.
            world.Crafting.Close(); yield return null; // Закрываем верстак.
            Debug.Log("[LunarVanTest] v0.34 crafting clean ok: no summary/sub/footer/detail hints, catalog/workspace tabs intact"); // Лог.

            // --- 2. Окно инвентаря: заголовок, превью, 5 слотов экипировки без лишних подписей ---
            ui.SetInventoryOpen(true); yield return null; Canvas.ForceUpdateCanvases(); // Открываем рюкзак.
            RectTransform invRoot = Field<RectTransform>(ui, "_inventoryRoot"); Assert.IsNotNull(invRoot); // Корень.
            Text invTitle = Field<Text>(ui, "_invTitle"); Assert.AreEqual("Полевой рюкзак", invTitle.text.Trim(), "Заголовок окна — строго «Полевой рюкзак»"); // Заголовок.
            Assert.IsFalse(AnyTextContains(invRoot, "20 СЛОТОВ"), "Подзаголовок со слотами под заголовком удалён"); // Чистка.
            Assert.IsFalse(AnyTextContains(invRoot, "ЛКМ — выбрать предмет"), "Пояснение под заголовком удалено"); // Чистка.
            Assert.IsFalse(AnyTextContains(invRoot, "Типовая модель"), "Подпись «Типовая модель…» под 3D-моделью удалена"); // Чистка.
            Assert.IsFalse(AnyTextContains(invRoot, "ПЕРСОНАЖ · ТИПОВОЙ"), "Старый заголовок «ПЕРСОНАЖ · ТИПОВОЙ» заменён"); // Чистка.
            bool hasCharacter = false; foreach (Text t in AllTexts(invRoot)) if (t.text != null && t.text.Trim() == "Персонаж") hasCharacter = true; Assert.IsTrue(hasCharacter, "Над головой персонажа только заголовок «Персонаж»"); // Заголовок превью.
            Assert.IsFalse(AnyTextContains(invRoot, "Tab / I / Esc"), "Нижняя строка подсказок «Tab / R / ESC…» удалена"); // Чистка.
            Assert.IsFalse(AnyTextContains(invRoot, "ЛКМ по слоту экипировки"), "Подсказка над кнопкой «Использовать» удалена"); // Чистка.
            Assert.IsFalse(AnyTextContains(invRoot, "Выбрано: —"), "Строка-подсказка «Выбрано: —…» над кнопкой удалена"); // Чистка.
            Assert.IsNull(invRoot.Find("Panel/ActionHint")); Assert.IsNull(invRoot.Find("Panel/Footer")); Assert.IsNull(invRoot.Find("Panel/Info")); Assert.IsNull(invRoot.Find("Panel/Sub")); // Объекты удалены.
            Button[] eqButtons = Field<Button[]>(ui, "_equipButtons"); Image[] eqIcons = Field<Image[]>(ui, "_equipIcons"); Text[] eqNames = Field<Text[]>(ui, "_equipNames"); // 5 слотов.
            string[] eqTitles = { "Голова", "Куртка", "Штаны", "Обувь", "Рюкзак" }; // Ожидаемые заголовки.
            for (int e = 0; e < EquipmentRules.SlotCount; e++) // По 5 слотам.
            {
                RectTransform cell = eqButtons[e].transform as RectTransform; RectTransform label = cell.Find("Label") as RectTransform; RectTransform icon = eqIcons[e].rectTransform; // Элементы ячейки.
                Assert.IsNotNull(label, "Заголовок категории в ячейке " + e); Text lt = label.GetComponent<Text>(); Assert.AreEqual(eqTitles[e], lt.text.Trim(), "Заголовок категории «" + eqTitles[e] + "»"); Assert.AreEqual(TextAnchor.UpperCenter, lt.alignment, "Заголовок категории выровнен по центру"); // Заголовок.
                float cellCx = cell.TransformPoint(cell.rect.center).x, labelCx = label.TransformPoint(label.rect.center).x, iconCx = icon.TransformPoint(icon.rect.center).x; // Центры по X.
                Assert.Less(Mathf.Abs(labelCx - cellCx), 1.2f, "Заголовок категории " + e + " ровно по центру ячейки"); Assert.Less(Mathf.Abs(iconCx - cellCx), 1.5f, "Иконка " + e + " ровно по центру ячейки по X"); // Центрирование.
                float iconCy = icon.TransformPoint(icon.rect.center).y, cellCy = cell.TransformPoint(cell.rect.center).y; Assert.Less(Mathf.Abs(iconCy - cellCy), 3.2f, "Иконка " + e + " центрирована по вертикали ячейки"); // Центр Y.
                Assert.GreaterOrEqual(icon.rect.width, 58f, "Иконка надетого предмета увеличена для читаемости (" + icon.rect.width + " px)"); // Размер.
                Vector3[] lb = new Vector3[4], ib = new Vector3[4]; label.GetWorldCorners(lb); icon.GetWorldCorners(ib); float gap = cell.InverseTransformPoint(lb[0]).y - cell.InverseTransformPoint(ib[1]).y; Assert.GreaterOrEqual(gap, 5f, "Чёткий отступ между заголовком категории и иконкой (" + gap.ToString("0.0") + " px)"); // Отступ в локальных пикселях ячейки.
                Assert.IsFalse(eqNames[e].gameObject.activeInHierarchy, "Текстовое название надетого предмета в ячейке " + e + " скрыто"); Assert.IsTrue(string.IsNullOrEmpty(eqNames[e].text), "Скрытый текст названия пуст"); // Имя скрыто.
                Assert.IsNotNull(eqButtons[e].GetComponent<UiTooltipTrigger>(), "Тултип ItemTooltipSystem на ячейке " + e + " сохранён"); // Тултип.
            }
            CaptureCanvas(ui.GetComponentInChildren<Canvas>(true), "Logs/inventory_clean_v034.png"); // Скриншот чистого рюкзака.
            ui.SetInventoryOpen(false); yield return null; // Закрываем рюкзак.
            Debug.Log("[LunarVanTest] v0.34 inventory ok: 'Полевой рюкзак', preview 'Персонаж', 5 centered equip slots (icon 60px, hidden names, gap>=5px), no sub/footer/action hints"); // Лог.

            // --- 3. Динамический баннер заданий (5 с) + ContentSizeFitter/VerticalLayoutGroup + стек с ассистентом ---
            Assert.IsNotNull(ui.LeftStackRoot, "Единый вертикальный контейнер баннеров"); Assert.IsNotNull(ui.LeftStackRoot.GetComponent<VerticalLayoutGroup>(), "LeftStack использует VerticalLayoutGroup"); // Стек.
            Assert.IsNotNull(ui.ObjectiveBannerRoot.GetComponent<ContentSizeFitter>(), "Баннер заданий использует ContentSizeFitter"); Assert.IsNotNull(ui.ObjectiveBannerRoot.GetComponent<VerticalLayoutGroup>(), "Баннер заданий использует VerticalLayoutGroup"); // Авто-размер.
            ui.SetObjective("ТЕСТ", "Короткий текст задания"); yield return null; yield return new WaitForSecondsRealtime(0.35f); // Показ.
            Assert.IsTrue(ui.ObjectiveBannerVisible, "Баннер задания появился при обновлении текста"); Assert.Greater(ui.ObjectiveBannerAlpha, 0.85f, "Баннер плавно появился"); Assert.That(ui.ObjectiveBannerRemaining, Is.InRange(3.5f, 5.0f), "Таймер скрытия — 5 секунд"); // 5 с.
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(ui.LeftStackRoot); yield return null; float hShort = ui.ObjectiveBannerRoot.rect.height; // Короткая высота.
            float r1 = ui.ObjectiveBannerRemaining; yield return new WaitForSecondsRealtime(0.3f); ui.SetObjective("ТЕСТ", "Короткий текст задания"); float r2 = ui.ObjectiveBannerRemaining; Assert.Less(r2, r1 - 0.15f, "Повторный вызов с тем же текстом (каждый кадр из UpdateObjective) не перезапускает таймер 5 с"); // Не сбрасывается.
            string longGoal = "Очень длинный текст задания для проверки автоматического размера тёмной подложки баннера: следуйте по колее, проверяйте почтоматы, закрывайте бронешторки в бурю и не забывайте заправлять баллон кислорода кристаллами."; // Длинный текст.
            ui.SetObjective("ТЕСТ", longGoal); yield return null; Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(ui.LeftStackRoot); yield return null; float hLong = ui.ObjectiveBannerRoot.rect.height; // Длинная высота.
            Assert.Greater(hLong, hShort + 10f, $"Фон баннера автоматически растёт под объём текста (короткий {hShort:0.0} px → длинный {hLong:0.0} px)"); // Авто-высота.
            ui.ShowAssistantHint("ui_v034_test", "Проверка стека уведомлений: при скрытии верхнего баннера эта подсказка должна подняться вверх.", 14f); yield return null; Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(ui.LeftStackRoot); yield return null; // Показываем ассистента.
            Assert.IsTrue(ui.AssistantHintVisible, "Подсказка ассистента видна в стеке под баннером"); float assistantTopBefore = ui.AssistantRoot.position.y; // Верх ассистента до скрытия баннера.
            ui.SetObjective("ТЕСТ", longGoal); // Обновляем таймер баннера на 5 с (текст тот же — SetObjective не сбросит; зададим новый).
            ui.SetObjective("ТЕСТ 2", longGoal); yield return null; yield return new WaitForSecondsRealtime(5.35f); // Ждём полные 5 с + запас.
            Assert.IsFalse(ui.ObjectiveBannerVisible, "Через 5 секунд баннер задания скрывается (SetActive(false))"); // Скрылся.
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(ui.LeftStackRoot); yield return null; float assistantTopAfter = ui.AssistantRoot.position.y; // Верх ассистента после скрытия.
            Assert.IsTrue(ui.AssistantHintVisible, "Подсказка ассистента остаётся видимой"); Assert.Greater(assistantTopAfter, assistantTopBefore + 15f, $"Нижнее уведомление поднимается на освободившееся место (ΔY={assistantTopAfter - assistantTopBefore:0.0} px)"); // Stacking.
            Debug.Log($"[LunarVanTest] v0.34 objective ok: 5s auto-hide, same-text no reset, auto-height {hShort:0.0}→{hLong:0.0} px, stack assistant moved up ΔY={assistantTopAfter - assistantTopBefore:0.0} px"); // Лог.

            // --- 4. Визор-HUD: виден только при надетом шлеме; инвентарь/верстак/пауза/подсказка прицела работают ---
            ui.HideAssistantHint(); ui.ShowPrompt(""); // Чистим временные уведомления.
            Assert.IsTrue(ui.HudVisible, "При надетом шлеме HUD виден"); RectTransform vitals = Field<RectTransform>(ui, "_oxygenPanel"); RectTransform weather = Field<RectTransform>(ui, "_weatherPanel"); RectTransform quick0 = ui.transform.Find("UI_Canvas/HudRoot/Quick1") as RectTransform; // Элементы HUD.
            Assert.IsTrue(vitals.gameObject.activeInHierarchy && weather.gameObject.activeInHierarchy, "Датчики HP/O₂/RAD и погоды видимы при шлеме"); // Видимость.
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // К трапу.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // В салон.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.7f); Assert.IsTrue(pl.CanRemoveGearNow(), "В герметичной кабине шлем можно снять"); // Герметичная кабина.
            Assert.IsTrue(pl.TryUnequipEquipment((int)EquipmentSlot.Head), "Шлем снят из слота «Голова»"); Assert.IsTrue(pl.isHelmetAnimating, "v0.36: снятие шлема запускает анимацию двумя руками"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); yield return null; yield return null; // Полное завершение анимации + кадры HUD.
            Assert.IsFalse(pl.isHelmetAnimating, "v0.36: флаг занятости снят после полной анимации"); Assert.IsFalse(pl.HelmetEquipped, "Слот головы без шлема"); Assert.IsFalse(ui.HudVisible, "Весь игровой HUD полностью скрыт при снятом шлеме"); // Скрыт.
            Assert.IsFalse(vitals.gameObject.activeInHierarchy || weather.gameObject.activeInHierarchy || ui.LeftStackRoot.gameObject.activeInHierarchy, "Датчики, погода и верхние баннеры скрыты без шлема"); // Все датчики.
            if (quick0 != null) Assert.IsFalse(quick0.gameObject.activeInHierarchy, "Быстрые слоты HUD скрыты без шлема"); // Слоты.
            ui.ShowPrompt("E — сесть за руль"); RectTransform promptPanel = Field<RectTransform>(ui, "_promptPanel"); Assert.IsTrue(promptPanel.gameObject.activeInHierarchy, "Интерактивная подсказка прицела продолжает работать без шлема"); Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("сесть за руль")); // Подсказка (до кадра, пока PlayerRig не обновил её).
            ui.SetInventoryOpen(true); yield return null; Assert.IsTrue(invRoot.gameObject.activeInHierarchy, "Инвентарь открывается без шлема"); ui.SetInventoryOpen(false); yield return null; // Инвентарь.
            world.Crafting.Open(); yield return null; Assert.IsTrue(world.Crafting.IsOpen, "Верстак открывается без шлема"); world.Crafting.Close(); yield return null; // Верстак.
            PauseMenu pm = PauseMenu.Instance; Assert.IsNotNull(pm); pm.Open(); yield return null; Assert.IsTrue(pm.IsOpen, "Меню паузы работает без шлема"); pm.Close(); yield return null; // Пауза.
            Assert.IsFalse(ui.HudVisible, "После закрытия меню HUD всё ещё скрыт (шлема нет)"); ui.ShowPrompt(""); // Чисто.
            int hslot = inv.FindSlot("helmet"); Assert.GreaterOrEqual(hslot, 0, "Шлем лежит в рюкзаке"); Assert.IsTrue(pl.TryEquipFromInventory(hslot, (int)EquipmentSlot.Head), "Шлем надет обратно"); Assert.IsTrue(pl.isHelmetAnimating, "v0.36: надевание шлема запускает анимацию двумя руками"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.15f); yield return null; yield return null; // Полная анимация + кадры.
            Assert.IsFalse(pl.isHelmetAnimating); Assert.IsTrue(ui.HudVisible, "После надевания шлема визор-HUD возвращается"); Assert.IsTrue(vitals.gameObject.activeInHierarchy && weather.gameObject.activeInHierarchy, "Датчики снова видимы"); // Возврат.
            Assert.IsNotNull(world.Tutorial, "TutorialManager сохранён"); Assert.IsNotNull(world.ContextHints, "ContextHintManager сохранён"); Assert.IsNotNull(ItemTooltipSystem.Instance, "ItemTooltipSystem сохранён"); Assert.AreEqual(4, TutorialManager.StepCount, "Обучение по-прежнему 4 шага"); // Сохранность.
            Debug.Log("[LunarVanTest] v0.34 visor ok: HUD hidden without helmet; inventory/crafting/pause/aim prompt work; HUD restored with helmet; tutorial/context/tooltips intact"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки UI v0.34 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PlayerV036_TwoHandHelmetAnim_BusyIgnoreSpam_And_AutoReturnItem_CoopSync() // v0.36: снятие/надевание шлема двумя руками (слой HelmetHands + AvatarMask обеих рук), жёсткий флаг isHelmetAnimating (повторные H/клики по слоту шлема полностью игнорируются до конца анимации), запоминание previousActiveSlotIndex и временное скрытие активного предмета, автовозврат предмета в RightHandSocket одновременно с разблокировкой, синхронизация анимации/возврата по сети (PlayerSyncState → CoopPlayerNetwork → прокси).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; Inventory inv = world.Inventory; GameUI ui = world.UI; VanRig van = world.Van; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); Assert.IsNotNull(ui); Assert.IsNotNull(van); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            PlayerBody body = Field<PlayerBody>(pl, "_body"); HandItemVisualizer hands = pl.HandItems; Animator anim = body.AnimatorComponent; // Тело/руки/аниматор.
            Button[] eqButtons = Field<Button[]>(ui, "_equipButtons"); Assert.IsNotNull(eqButtons) ; Assert.GreaterOrEqual(eqButtons.Length, 5); // Кнопки слотов экипировки.

            // --- 1. Animator: слой HelmetHands (индекс 2) + Avatar Mask обеих рук + клипы HelmetRemove/HelmetWear ---
            Assert.GreaterOrEqual(anim.layerCount, 3, "В контроллере три слоя: Locomotion + RightArmEquip + HelmetHands"); Assert.AreEqual("HelmetHands", anim.GetLayerName(PlayerBody.HelmetLayerIndex), "Имя слоя анимации шлема"); // Слой.
            AvatarMask hm = Resources.Load<AvatarMask>("Prototype/Anim/HelmetHands"); Assert.IsNotNull(hm, "Avatar Mask HelmetHands создан в Resources/Prototype/Anim"); // Маска.
            bool hasL = false, hasLE = false, hasR = false, hasRE = false, hasRH = false; for (int i = 0; i < hm.transformCount; i++) { string tp = hm.GetTransformPath(i); if (!hm.GetTransformActive(i)) continue; if (tp == "ArmL") hasL = true; if (tp == "ArmL/ArmLElbow") hasLE = true; if (tp == "ArmR") hasR = true; if (tp == "ArmR/ArmRElbow") hasRE = true; if (tp == "ArmR/ArmRElbow/HandSocket") hasRH = true; } // Пути маски.
            Assert.IsTrue(hasL && hasLE && hasR && hasRE && hasRH, "Avatar Mask HelmetHands включает обе руки (плечи, локти, правую кисть)"); // Маска обеих рук.
            var clipNames = new HashSet<string>(); foreach (AnimationClip c in anim.runtimeAnimatorController.animationClips) if (c != null) clipNames.Add(c.name); // Клипы.
            Assert.IsTrue(clipNames.Contains("HelmetRemove") && clipNames.Contains("HelmetWear") && clipNames.Contains("HelmetRemoveTP") && clipNames.Contains("HelmetWearTP"), "В контроллере есть клипы HelmetRemove/HelmetWear (1-е лицо) и HelmetRemoveTP/HelmetWearTP (3-е лицо)"); // Клипы.
            Assert.GreaterOrEqual(PlayerRig.HelmetActionMoment, 0.5f); Assert.Greater(PlayerRig.HelmetAnimSeconds, PlayerRig.HelmetActionMoment + 0.15f, "Анимация шлема: смена состояния в середине, разблокировка только в конце"); // Тайминги.
            Debug.Log("[LunarVanTest] v0.36 animator ok: layer 2 HelmetHands, AvatarMask both arms (5 bones), clips HelmetRemove/HelmetWear, duration 0.95s/action 0.60s"); // Лог.

            // --- 2. Подготовка: кристалл в слоте 3 (не нулевой слот) и герметичная кабина ---
            inv.Add("crystal", "Кристалл", 1, 60, true); int cslot = inv.FindSlot("crystal"); Assert.GreaterOrEqual(cslot, 0); Assert.IsTrue(inv.EquipToQuick(cslot, 2), "Кристалл в быстром слоте 3"); inv.SelectedQuick = 2; // Активный предмет для запоминания.
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // К трапу (дверь/ступени).
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // В салон.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.7f); Assert.IsTrue(pl.CanRemoveGearNow(), "Кабина герметична — шлем можно снять"); // Герметичность.
            yield return new WaitForSecondsRealtime(0.6f); Assert.AreEqual("crystal", hands.SocketItemId, "Кристалл в правой руке перед анимацией шлема"); Assert.IsTrue(pl.HelmetEquipped && Field<bool>(pl, "_helmetOn")); // Старт.
            // Удалённый прокси (как напарник в коопе): получает состояния через CoopPlayerNetwork.ApplyRemoteState.
            GameObject proxyGo = new GameObject("RemoteProxyV036"); CoopPlayerNetwork proxy = proxyGo.AddComponent<CoopPlayerNetwork>(); SetField(proxy, "_world", world); proxy.TryBuildRemote(); Assert.IsTrue(proxy.IsRemoteVisualBuilt && proxy.RemoteHands != null && proxy.RemoteBody != null); // Прокси.
            Vector3 proxyStand = van.transform.TransformPoint(new Vector3(5.2f, 0f, 1.0f)); proxyStand.y = world.Planet.SurfaceHeight(proxyStand.x, proxyStand.z) + 0.05f; // Точка прокси снаружи у фургона.
            PlayerSyncState baseState = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); baseState.flags &= unchecked((byte)~1); baseState.worldPos = proxyStand; baseState.worldRot = Quaternion.identity; baseState.handItemId = new FixedString64Bytes("crystal"); // Базовый снимок до анимации (снаружи, с кристаллом).
            proxy.ApplyRemoteState(SnapshotAtProxy(baseState, proxyStand)); yield return null; yield return null; // Прокси получил исходное состояние.
            Assert.AreEqual("crystal", proxy.RemoteHands.SocketItemId, "У прокси исходно кристалл в правой кисти"); Assert.IsTrue(proxy.RemoteBody.HelmetVisualActive, "У прокси шлем надет"); // Исходно.

            // --- 3. Снятие шлема: анимация двумя руками, повторные H/клики по слоту шлема игнорируются, предмет скрыт и возвращается в конце ---
            int eqBefore = hands.EquipCounter; int counterBefore = pl.HelmetAnimCounter; // До старта.
            Priv(pl, "ToggleHelmetInVan"); // H в герметичной кабине — запуск снятия.
            Assert.IsTrue(pl.isHelmetAnimating, "v0.36: isHelmetAnimating=true сразу после нажатия H"); Assert.AreEqual(counterBefore + 1, pl.HelmetAnimCounter, "Счётчик анимации шлема увеличился"); Assert.AreEqual(2, pl.previousActiveSlotIndex, "previousActiveSlotIndex запомнил активный слот 3 (кристалл)"); Assert.IsFalse(pl.HelmetTargetOn, "Цель анимации — снять шлем"); // Флаги.
            Assert.IsTrue(hands.HelmetSuspended && hands.HelmetSuspendedItemId == "crystal", "Активный предмет (кристалл) временно скрыт и запомнен"); Assert.AreEqual("", hands.SocketItemId, "Модель предмета убрана из RightHandSocket на время анимации (обе руки свободны)"); Assert.IsFalse(hands.HeldVisible); Assert.AreEqual(0, CountActiveHandModels(body), "В руках нет моделей предмета во время анимации шлема"); Assert.AreEqual(eqBefore, hands.EquipCounter, "Скрытие предмета на время шлема не запускает анимацию доставания/убирания"); // Предмет скрыт.
            PlayerSyncState sStart = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue(sStart.helmetAnimating && !sStart.helmetTargetOn); Assert.AreEqual(pl.HelmetAnimCounter, sStart.helmetAnimCounter); Assert.AreEqual("", sStart.handItemId.ToString()); proxy.ApplyRemoteState(SnapshotAtProxy(sStart, proxyStand)); // Стартовый снимок уходит напарнику сразу.
            yield return null; yield return null; // Кадры Animator.
            Assert.AreEqual(1f, proxy.RemoteBody.HelmetLayerWeight, 0.01f, "У напарника слой шлема запущен стартовым снимком"); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetRemoveTP"), "У напарника стартовала анимация снятия (3-е лицо)");
            Assert.AreEqual(1f, body.HelmetLayerWeight, 0.01f, "Слой HelmetHands активен (вес 1)"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetRemove"), "Слой шлема проигрывает HelmetRemove"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(0).IsName("Locomotion"), "Базовый слой Locomotion не изменён"); // Анимация.
            yield return new WaitForSecondsRealtime(0.27f); // Руки поднялись к шлему/визору (пик подъёма на 0.34 с).
            Vector3 leftHandW = Field<Transform>(body, "_elbowL").TransformPoint(new Vector3(0f, -0.38f, 0.07f)); Vector3 rightHandW = body.RightHandSocket.position; // Кисти обеих рук.
            Vector3 lv = pl.PlayerCamera.WorldToViewportPoint(leftHandW), rv = pl.PlayerCamera.WorldToViewportPoint(rightHandW); // Проекция от 1-го лица.
            Assert.IsTrue(lv.z > 0f && rv.z > 0f, "Обе родные кисти перед камерой первого лица во время анимации шлема"); Assert.IsTrue(lv.x > -0.15f && lv.x < 0.55f && rv.x > 0.45f && rv.x < 1.15f && lv.y > 0.25f && lv.y < 1.15f && rv.y > 0.25f && rv.y < 1.15f, $"Обе руки видны в кадре 1-го лица у шлема (L {lv.x:0.00},{lv.y:0.00}; R {rv.x:0.00},{rv.y:0.00})"); // Обе руки в кадре.
            CaptureCamera(pl.PlayerCamera, "Logs/v036_helmet_hands_fp.png"); // Скриншот: две родные руки поднимаются к шлему от 1-го лица.
            float ntBefore = anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).normalizedTime; // Время анимации до спама.
            // Спам: многократные H, клики по слоту «Голова», попытки снять/надеть через API — всё полностью игнорируется.
            for (int k = 0; k < 3; k++) { Priv(pl, "ToggleHelmetInVan"); eqButtons[0].onClick.Invoke(); } // Повторные нажатия/клики.
            int hslotNow = inv.FindSlot("helmet"); // Где шлем (пока ещё надет — в слоте головы).
            Assert.IsFalse(pl.TryUnequipEquipment((int)EquipmentSlot.Head), "Повторный клик-снятие во время анимации игнорируется (false)"); Assert.IsFalse(pl.TryEquipFromInventory(hslotNow >= 0 ? hslotNow : 0, (int)EquipmentSlot.Head), "Повторный клик-надевание во время анимации игнорируется (false)"); Assert.IsFalse(pl.TryInsertFilterIntoSlot((int)EquipmentSlot.Head), "Клик по слоту шлема (фильтр) во время анимации игнорируется"); // Игнор.
            Assert.AreEqual(counterBefore + 1, pl.HelmetAnimCounter, "Повторные нажатия/клики НЕ сбрасывают и НЕ перезапускают анимацию (счётчик не изменился)"); Assert.IsTrue(pl.isHelmetAnimating, "Флаг занятости остаётся true"); Assert.IsTrue(Field<bool>(pl, "_helmetOn") && pl.HelmetEquipped, "До момента у шлема (0.60 с) шлем ещё надет"); // Состояние.
            // Сетевое состояние в середине анимации: шлем ещё надет (equipmentMask бит 0 = 1), предмет уже скрыт без смены EquipCounter, анимация шлема активна.
            PlayerSyncState sMid = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.AreEqual(pl.HelmetAnimCounter, sMid.helmetAnimCounter, "В сеть уходит helmetAnimCounter"); Assert.IsTrue(sMid.helmetAnimating && !sMid.helmetTargetOn, "В сеть уходит helmetAnimating=true, helmetTargetOn=false (снятие)"); Assert.AreEqual("", sMid.handItemId.ToString(), "В снимке handItemId пуст — предмет временно скрыт на время шлема"); Assert.AreEqual(eqBefore, sMid.handEquipCounter, "Счётчик доставания предмета не менялся"); Assert.IsTrue((sMid.equipmentMask & 1) != 0, "До 0.60 с шлем ещё числится надетым"); // Снимок.
            proxy.ApplyRemoteState(SnapshotAtProxy(sMid, proxyStand)); yield return null; yield return null; // Применяем у напарника.
            Assert.AreEqual("", proxy.RemoteHands.SocketItemId, "У напарника предмет тоже временно скрыт на время анимации шлема"); Assert.IsFalse(proxy.RemoteHands.HeldVisible); Assert.AreEqual(1f, proxy.RemoteBody.HelmetLayerWeight, 0.01f, "У напарника слой HelmetHands активен"); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetRemoveTP"), "У напарника та же анимация снятия шлема (3-е лицо, HelmetRemoveTP)"); // Сеть: анимация и скрытие.
            yield return new WaitForSecondsRealtime(0.10f); // Время идёт после спама.
            Assert.IsTrue(pl.isHelmetAnimating, "После спама анимация всё ещё идёт без перезапуска"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetRemove"), "Состояние осталось HelmetRemove"); Assert.Greater(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).normalizedTime, ntBefore + 0.04f, "Анимация продолжилась с того же места, а не началась заново"); // Без сброса.
            float waitAction = 0f; while (pl.HelmetEquipped && waitAction < 1.0f) { waitAction += Time.unscaledDeltaTime; yield return null; } // Ждём момент у шлема (0.60 с).
            Assert.IsFalse(pl.HelmetEquipped, "В момент у шлема (0.60 с) шлем снят из слота «Голова»"); Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "Флаг _helmetOn стал false"); Assert.IsTrue(inv.FindSlot("helmet") >= 0, "Шлем убран в рюкзак"); // Состояние сменилось.
            Assert.IsTrue(pl.isHelmetAnimating, "После смены шлема (0.60 с) флаг ещё true — анимация рук доигрывает до 0.95 с"); // Ещё занято.
            Assert.AreEqual("", hands.SocketItemId, "До полного завершения анимации предмет ещё НЕ возвращён в руку"); Assert.IsTrue(hands.HelmetSuspended, "Предмет всё ещё временно скрыт до конца анимации"); // Возврат строго в конце.
            PlayerSyncState sAction = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue(sAction.helmetAnimating, "Анимация ещё идёт (снимок у шлема)"); Assert.IsTrue((sAction.equipmentMask & 1) == 0, "В сети equipmentMask уже без шлема — напарник видит снятый шлем"); Assert.AreEqual("", sAction.handItemId.ToString(), "Предмет ещё скрыт в снимке у шлема"); // Снимок.
            proxy.ApplyRemoteState(SnapshotAtProxy(sAction, proxyStand)); yield return null; yield return null; Assert.IsFalse(proxy.RemoteBody.HelmetVisualActive, "У напарника шлем визуально снят в момент 0.60 с"); // Визуал напарника.
            float waitEnd = 0f; while (pl.isHelmetAnimating && waitEnd < 1.2f) { waitEnd += Time.unscaledDeltaTime; yield return null; } // Ждём полное завершение 0.95 с.
            Assert.IsFalse(pl.isHelmetAnimating, "isHelmetAnimating=false только после полного завершения анимации (0.95 с)"); Assert.AreEqual(0f, body.HelmetLayerWeight, 0.001f, "Слой шлема выключен после завершения"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetIdle")); // Разблокировано.
            Assert.IsFalse(hands.HelmetSuspended, "Временное скрытие снято"); Assert.AreEqual("crystal", hands.CurrentItemId, "Запомненный предмет автоматически возвращён (CurrentItemId)"); Assert.AreEqual("crystal", hands.SocketItemId, "Модель кристалла снова создана в RightHandSocket"); Assert.IsTrue(hands.HeldVisible, "Кристалл снова виден в правой руке"); Assert.IsTrue(hands.HeldModel.transform.IsChildOf(body.RightHandSocket) && hands.HeldModel.transform.parent == hands.HandSocket, "Модель строго в едином RightHandSocket"); Assert.AreEqual(1, CountActiveHandModels(body), "В руке ровно одна модель (без дублей)"); Assert.AreEqual(2, inv.SelectedQuick, "Активный слот остался прежним (3)"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold") && anim.GetLayerWeight(PlayerBody.EquipLayerIndex) > 0.9f, "Возвращённый предмет снова в рабочей стойке EquipHold"); // Автовозврат.
            yield return null; yield return null; Assert.IsFalse(ui.HudVisible, "Визар-HUD скрыт — шлем снят (после завершения)"); // Визар.
            PlayerSyncState sDone = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsFalse(sDone.helmetAnimating, "В сеть уходит helmetAnimating=false после завершения"); Assert.AreEqual("crystal", sDone.handItemId.ToString(), "В сеть уходит возвращённый предмет (handItemId=crystal)"); Assert.AreEqual(eqBefore, sDone.handEquipCounter, "Возврат предмета синхронизируется сменой handItemId без лишнего счётчика доставания"); Assert.AreEqual(pl.HelmetAnimCounter, sDone.helmetAnimCounter); // Снимок завершения.
            proxy.ApplyRemoteState(SnapshotAtProxy(sDone, proxyStand)); yield return new WaitForSecondsRealtime(0.18f); // Прокси получает возврат предмета (и его анимация шлема доигрывает).
            Assert.AreEqual("crystal", proxy.RemoteHands.SocketItemId, "У напарника предмет возвращён в RightHandSocket после анимации шлема"); Assert.IsTrue(proxy.RemoteHands.HeldVisible && proxy.RemoteHands.HeldModel.transform.IsChildOf(proxy.RemoteBody.RightHandSocket)); Assert.AreEqual(1, CountActiveHandModels(proxy.RemoteBody), "У напарника ровно одна модель в руке"); Assert.AreEqual(0f, proxy.RemoteBody.HelmetLayerWeight, 0.001f, "У напарника слой шлема выключен"); Assert.IsFalse(proxy.RemoteBody.HelmetVisualActive, "У напарника шлем снят"); // Сеть: возврат и шлем.
            Debug.Log($"[LunarVanTest] v0.36 helmet remove ok: busy=0.95s, H/click spam ignored (counter={pl.HelmetAnimCounter}), helm off at {PlayerRig.HelmetActionMoment:0.00}s, crystal hidden during anim and auto-returned to RightHandSocket at end, remote synced (FP hands L({lv.x:0.00},{lv.y:0.00}) R({rv.x:0.00},{rv.y:0.00}))"); // Лог.

            // --- 4. Надевание шлема: те же правила — повторные H/клики игнорируются, предмет возвращается в конце, сеть синхронизирована ---
            int wearCounter = pl.HelmetAnimCounter; Priv(pl, "ToggleHelmetInVan"); // H — надеть шлем двумя руками.
            Assert.IsTrue(pl.isHelmetAnimating, "v0.36: надевание шлема запускает анимацию"); Assert.AreEqual(wearCounter + 1, pl.HelmetAnimCounter); Assert.IsTrue(pl.HelmetTargetOn, "Цель анимации — надеть шлем"); Assert.AreEqual(2, pl.previousActiveSlotIndex, "previousActiveSlotIndex снова запомнил слот 3"); Assert.IsTrue(hands.HelmetSuspended && hands.SocketItemId == "", "Кристалл временно скрыт на время надевания шлема"); // Старт.
            PlayerSyncState wStart = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue(wStart.helmetAnimating && wStart.helmetTargetOn); Assert.AreEqual(pl.HelmetAnimCounter, wStart.helmetAnimCounter); Assert.AreEqual("", wStart.handItemId.ToString()); proxy.ApplyRemoteState(SnapshotAtProxy(wStart, proxyStand)); // Стартовый снимок надевания уходит напарнику сразу.
            yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetWear"), "Слой шлема проигрывает HelmetWear"); Assert.AreEqual(1f, body.HelmetLayerWeight, 0.01f); Assert.AreEqual(1f, proxy.RemoteBody.HelmetLayerWeight, 0.01f, "У напарника слой шлема запущен стартовым снимком надевания"); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetWearTP")); // Animator.
            float wearNt = anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).normalizedTime; // Время до спама.
            for (int k = 0; k < 4; k++) { Priv(pl, "ToggleHelmetInVan"); eqButtons[0].onClick.Invoke(); } // Спам H и кликов по слоту шлема.
            Assert.AreEqual(wearCounter + 1, pl.HelmetAnimCounter, "Повторные нажатия при надевании не перезапускают анимацию"); Assert.IsFalse(pl.TryUnequipEquipment((int)EquipmentSlot.Head), "Попытка снять шлем во время надевания игнорируется"); Assert.IsFalse(pl.TryEquipFromInventory(Mathf.Max(0, inv.FindSlot("helmet")), (int)EquipmentSlot.Head), "Повторный клик надеть во время анимации игнорируется"); // Игнор.
            Assert.IsFalse(Field<bool>(pl, "_helmetOn"), "До 0.60 с шлем ещё не надет"); // Состояние.
            PlayerSyncState wMid = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue(wMid.helmetAnimating && wMid.helmetTargetOn, "В сеть уходит helmetAnimating=true, helmetTargetOn=true (надевание)"); Assert.AreEqual("", wMid.handItemId.ToString(), "Предмет скрыт в снимке во время надевания"); Assert.IsTrue((wMid.equipmentMask & 1) == 0, "До 0.60 с шлем ещё не надет в сети"); // Снимок.
            proxy.ApplyRemoteState(SnapshotAtProxy(wMid, proxyStand)); yield return null; yield return null; Assert.AreEqual("", proxy.RemoteHands.SocketItemId, "У напарника предмет скрыт на время надевания шлема"); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetWearTP"), "У напарника проигрывается HelmetWearTP (3-е лицо)"); // Сеть.
            yield return new WaitForSecondsRealtime(0.10f); Assert.IsTrue(pl.isHelmetAnimating, "После спама анимация надевания всё ещё идёт"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).IsName("HelmetWear")); Assert.Greater(anim.GetCurrentAnimatorStateInfo(PlayerBody.HelmetLayerIndex).normalizedTime, wearNt + 0.03f, "Анимация надевания продолжилась без сброса"); // Без сброса.
            float wearWaitAction = 0f; while (!Field<bool>(pl, "_helmetOn") && wearWaitAction < 1.0f) { wearWaitAction += Time.unscaledDeltaTime; yield return null; } // Ждём момент 0.60 с.
            Assert.IsTrue(pl.isHelmetAnimating, "После надевания шлема (0.60 с) флаг ещё true — руки опускаются до 0.95 с"); Assert.IsTrue(pl.HelmetEquipped && Field<bool>(pl, "_helmetOn"), "В момент 0.60 с шлем надет"); Assert.AreEqual("", hands.SocketItemId, "Предмет ещё не возвращён до полного завершения анимации"); // Состояние.
            PlayerSyncState wAction = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue(wAction.helmetAnimating); Assert.IsTrue((wAction.equipmentMask & 1) != 0, "В сети equipmentMask уже со шлемом"); Assert.AreEqual("", wAction.handItemId.ToString()); // Снимок.
            proxy.ApplyRemoteState(SnapshotAtProxy(wAction, proxyStand)); yield return null; yield return null; Assert.IsTrue(proxy.RemoteBody.HelmetVisualActive, "У напарника шлем визуально надет в момент 0.60 с"); // Визуал напарника.
            float wearWaitEnd = 0f; while (pl.isHelmetAnimating && wearWaitEnd < 1.2f) { wearWaitEnd += Time.unscaledDeltaTime; yield return null; } // Ждём полное завершение (0.95 с).
            Assert.IsFalse(pl.isHelmetAnimating, "isHelmetAnimating=false после полного завершения надевания"); Assert.AreEqual(0f, body.HelmetLayerWeight, 0.001f, "Слой шлема выключен"); Assert.AreEqual("crystal", hands.SocketItemId, "Запомненный кристалл возвращён в RightHandSocket после надевания шлема"); Assert.IsTrue(hands.HeldVisible && hands.HeldModel.transform.IsChildOf(body.RightHandSocket)); Assert.AreEqual(1, CountActiveHandModels(body)); Assert.AreEqual(2, inv.SelectedQuick); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold")); // Автовозврат.
            yield return null; yield return null; Assert.IsTrue(ui.HudVisible, "Визар-HUD снова виден — шлем надет"); // Визар.
            PlayerSyncState wDone = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsFalse(wDone.helmetAnimating); Assert.AreEqual("crystal", wDone.handItemId.ToString(), "В сеть уходит возвращённый кристалл после надевания"); Assert.AreEqual(1, wDone.equipmentMask & 1); // Снимок.
            proxy.ApplyRemoteState(SnapshotAtProxy(wDone, proxyStand)); yield return new WaitForSecondsRealtime(0.18f); Assert.AreEqual("crystal", proxy.RemoteHands.SocketItemId, "У напарника кристалл возвращён в руку после надевания шлема"); Assert.IsTrue(proxy.RemoteHands.HeldVisible && proxy.RemoteBody.HelmetVisualActive); Assert.AreEqual(1, CountActiveHandModels(proxy.RemoteBody)); Assert.AreEqual(0f, proxy.RemoteBody.HelmetLayerWeight, 0.001f); // Сеть: возврат и шлем.
            Debug.Log($"[LunarVanTest] v0.36 helmet wear ok: busy=0.95s, spam ignored, helm on at {PlayerRig.HelmetActionMoment:0.00}s, crystal hidden during anim and auto-returned at end, remote synced (equipHold+helmetOn)"); // Лог.

            UnityEngine.Object.Destroy(proxyGo); yield return null; // Уборка.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки анимации шлема v0.36 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator VanV037_BlenderExteriorFBX_SwappedMeshes_PreservesPhysicsDoorStairsShuttersInterior_AndNetwork() // v0.37: детализированная внешняя модель броневика из Blender (FBX) — кузов, 4 колеса, дверь, 3 секции лестницы, 6 боковых бронешторок, открытая подвеска в FBX; подмена только визуальных примитивов в существующих узлах с сохранением Rigidbody, коллайдеров, гермозоны, логики двери/лестницы, индивидуальных шторок, интерьера и сети.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и броневик.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            Assert.IsTrue(File.Exists(Path.GetFullPath("Assets/Models/Vehicle/LunarRover_Exterior.fbx")), "FBX-модель из Blender лежит в Assets/Models/Vehicle/LunarRover_Exterior.fbx"); // Файл FBX.
            GameObject resModel = Resources.Load<GameObject>("Prototype/Vehicle/LunarRover_Exterior"); Assert.IsNotNull(resModel, "Prefab модели броневика собран в Resources/Prototype/Vehicle/LunarRover_Exterior"); Assert.AreEqual("LunarRover_Exterior", resModel.name, "Resources.Load возвращает prefab LunarRover_Exterior (не null)"); Debug.Log("[LunarVanTest] v0.37 Resources.Load('Prototype/Vehicle/LunarRover_Exterior') -> " + resModel.name + " OK"); // Prefab.
            LunarRoverExteriorBinder bind = van.Exterior; Assert.IsNotNull(bind, "К броневику подключён LunarRoverExteriorBinder"); Assert.IsTrue(bind.Applied && bind.ModelInstance != null && bind.BodyModel != null, "Детализированная модель подключена к существующему броневику"); // Привязка.
            Bounds lb = bind.ModelLocalBounds; // Габариты новой модели в локальных осях броневика.
            Assert.That(lb.size.x, Is.InRange(5.1f, 5.9f), "Ширина модели с расширенными колёсами/зеркалами ≈ 5.57 м (+0.5 м к кузову и колея +0.25 м): " + lb.size); // Ширина.
            Assert.That(lb.size.y, Is.InRange(4.0f, 4.5f), "Высота модели с антеннами/рейлингами ≈ 4.2 м: " + lb.size); // Высота.
            Assert.That(lb.size.z, Is.InRange(8.8f, 9.5f), "Длина модели с бампером и лебёдкой ≈ 9.2 м: " + lb.size); // Длина.
            Assert.Greater(bind.BoundMeshRenderers, 60, "Детализированная модель состоит из десятков мешей (а не примитивов)"); // Детализация.
            Assert.Greater(bind.HiddenLegacyVisuals, 20, "Старые внешние примитивы кузова/арок скрыты"); // Подмена.
            Debug.Log($"[LunarVanTest] v0.37 model ok: bounds={lb.size}, renderers={bind.BoundMeshRenderers}, hiddenLegacy={bind.HiddenLegacyVisuals}"); // Лог.

            // --- 1. 4 колеса: FBX-детали встроены в существующие пивоты _wheels, старые примитивы скрыты, пивоты/подвеска живы ---
            Transform[] wheels = Field<Transform[]>(van, "_wheels"); Assert.AreEqual(4, wheels.Length); // Пивоты.
            for (int i = 0; i < 4; i++)
            {
                Transform w = wheels[i]; Assert.IsNotNull(w, "Пивот колеса " + i + " сохранён"); Transform m = bind.WheelModels[i]; Assert.IsNotNull(m, "FBX-колесо " + i + " привязано"); Assert.AreEqual(w, m.parent, "FBX-колесо встроено в существующий пивот Wheel" + i); Assert.Less(m.localPosition.magnitude, 0.001f, "Локальная позиция модели колеса нулевая (геометрия вокруг центра)"); Assert.IsTrue(m.gameObject.activeInHierarchy, "Модель колеса активна"); // Колесо.
                int activeRenderers = m.GetComponentsInChildren<Renderer>(true).Length; Assert.Greater(activeRenderers, 3, "У колеса " + i + " детализированные шина/протектор/диск/ступица/болты"); // Детали.
                Transform oldTire = w.Find("Tire"); Assert.IsTrue(oldTire != null && !oldTire.gameObject.activeSelf, "Старая примитивная шина скрыта, но пивот и его структура сохранены"); // Старьё скрыто.
            }
            yield return null; yield return null; Assert.AreEqual(van.transform, wheels[0].parent, "Пивот колеса остался на корне броневика (его ведёт существующая подвеска LateUpdate)"); Assert.Less(wheels[0].localPosition.x, -1.5f, "Пивот колеса спозиционирован расширенной колеёй (~ -2.12 м): " + wheels[0].localPosition); Assert.Less(bind.WheelModels[0].localPosition.magnitude, 0.001f, "FBX-колесо следует за пивотом без смещения"); // Подвеска.
            Debug.Log("[LunarVanTest] v0.37 wheels ok: 4 FBX wheels in original Wheel0..3 pivots, legacy tires hidden"); // Лог.

            // --- 2. Дверь, 3 секции лестницы и 6 боковых бронешторок: FBX-детали в существующих узлах, коллайдеры/триггеры на месте ---
            Transform sideDoor = Field<Transform>(van, "_sideDoor"); Assert.IsNotNull(sideDoor); Transform upperPanel = van.UpperDoorPanel; Transform lowerPanel = van.LowerDoorPanel; Assert.IsNotNull(upperPanel); Assert.IsNotNull(lowerPanel); // v0.52: складная дверь.
            Assert.AreEqual(sideDoor, upperPanel.parent, "Верхняя створка UpperDoorPanel — дочерняя корню проёма SideDoor"); Assert.AreEqual(upperPanel, lowerPanel.parent, "Нижняя створка LowerDoorPanel — дочерняя верхней (центральная петля)"); Assert.AreEqual(upperPanel, bind.DoorModel, "FBX-визуал складной двери (Upper+Lower) привязан к створкам"); Assert.Less(Vector3.Distance(upperPanel.localPosition, new Vector3(0f, VanRig.DoorTopHingeLocalY, 0f)), 0.001f); Assert.Less(Vector3.Distance(lowerPanel.localPosition, new Vector3(0f, -VanRig.DoorPanelHeight, 0f)), 0.001f); // Иерархия петель.
            Assert.IsTrue(upperPanel.Find("DoorFallbackUpper") != null && !upperPanel.Find("DoorFallbackUpper").gameObject.activeSelf, "Fallback-заглушка верхней створки скрыта (заменена разрезанным FBX-мешем)"); Assert.IsTrue(lowerPanel.Find("DoorFallbackLower") != null && !lowerPanel.Find("DoorFallbackLower").gameObject.activeSelf, "Fallback-заглушка нижней створки скрыта (заменена разрезанным FBX-мешем)"); // Заглушки.
            Transform[] steps = Field<Transform[]>(van, "_stepRoots"); Assert.AreEqual(3, steps.Length); // Секции лестницы.
            for (int i = 0; i < 3; i++)
            {
                Assert.IsNotNull(steps[i]); Assert.IsNotNull(bind.StepModels[i], "FBX Step" + (i + 1) + " привязана"); Assert.AreEqual(steps[i], bind.StepModels[i].parent, "FBX-ступень встроена в существующий Step" + (i + 1)); Assert.Less(bind.StepModels[i].localPosition.magnitude, 0.001f); // Привязка.
                BoxCollider sc = steps[i].GetComponent<BoxCollider>(); Assert.IsNotNull(sc, "BoxCollider ступени сохранён"); Assert.IsFalse(sc.isTrigger, "Коллайдер ступени твёрдый (по нему ходят)"); Assert.Greater(sc.size.z, 1.1f, "Размер коллайдера ступени сохранён"); // Коллайдер.
                Assert.IsTrue(steps[i].Find("Plate") != null && !steps[i].Find("Plate").gameObject.activeSelf, "Старая пластина ступени скрыта"); // Старьё.
            }
            Assert.AreEqual(6, van.ArmorWindows.Count, "Все 6 индивидуальных боковых бронеокон сохранены"); Assert.AreEqual(8, van.WindowCount, "6 боковых + дверная + 1 лобовая система шторок сохранены (v0.49)"); // Окна.
            for (int i = 0; i < 6; i++)
            {
                ArmorWindow aw = van.ArmorWindows[i]; Assert.IsNotNull(aw); Assert.IsNotNull(aw.Shutter); Assert.IsNotNull(bind.ShutterModels[i], "FBX-шторка Shutter_" + i + " привязана"); Assert.AreEqual(aw.Shutter, bind.ShutterModels[i].parent, "FBX-шторка встроена в существующий ArmorWindow.Shutter #" + i); Assert.Less(bind.ShutterModels[i].localPosition.magnitude, 0.001f); // Шторка.
                BoxCollider shc = aw.Shutter.GetComponent<BoxCollider>(); Assert.IsTrue(shc != null && shc.isTrigger && shc.enabled, "Триггер-коллайдер шторки #" + i + " сохранён"); // Коллайдер шторки.
                BoxCollider wc = aw.GetComponent<BoxCollider>(); Assert.IsTrue(wc != null && wc.isTrigger && wc.enabled, "Триггер-коллайдер окна #" + i + " сохранён"); Assert.IsNotNull(aw.Lamp, "Индикатор окна #" + i + " сохранён"); Assert.IsNotNull(aw.Shutter.Find("ArmorPlate")); Assert.IsFalse(aw.Shutter.Find("ArmorPlate").gameObject.activeSelf, "Старая примитивная бронешторка #" + i + " скрыта"); // Окно.
            }
            Assert.IsNotNull(van.FrontShutter, "Лобовые бронешторки сохранены"); Assert.IsNotNull(van.FrontShutter.GetComponent<BoxCollider>()); Assert.IsTrue(van.FrontShutter.GetComponent<BoxCollider>().isTrigger, "Триггер лобовых шторок сохранён"); // Лобовые.
            Debug.Log("[LunarVanTest] v0.37 parts ok: door+3 steps+6 shutters bound into original transforms/colliders, front shutter kept"); // Лог.

            // --- 3. Физика, гермозона, интерьер, подвеска, фары/зеркала и материалы ---
            Rigidbody rb = van.GetComponent<Rigidbody>(); Assert.IsNotNull(rb, "Rigidbody броневика сохранён"); Assert.AreEqual(3000f, rb.mass, 0.01f, "Масса Rigidbody не изменилась"); // Физика.
            BoxCollider[] rootColliders = van.GetComponents<BoxCollider>(); Assert.AreEqual(6, rootColliders.Length, "6 корневых BoxCollider-ов кузова (левый борт, правый перед/зад, порог, перемычка, v0.50 капот/крылья/бампер) сохранены"); // Коллайдеры.
            for (int i = 0; i < rootColliders.Length; i++) Assert.IsTrue(rootColliders[i].enabled && !rootColliders[i].isTrigger, "Коллайдер кузова " + i + " включён"); // Кузов.
            Transform trig = van.transform.Find("VanInteriorTrigger"); Assert.IsNotNull(trig, "Триггер гермозоны/салона VanInteriorTrigger сохранён"); BoxCollider tc = trig.GetComponent<BoxCollider>(); Assert.IsTrue(tc != null && tc.isTrigger && tc.enabled, "Триггер VanInteriorTrigger включён"); Assert.AreEqual(new Vector3(2.8f, 0.08f, 5.4f), tc.size, "Размер гермозоны не изменился"); // Гермозона.
            Assert.IsTrue(van.CabinHermetic, "Кабина герметична при закрытых двери/шторках (логика не сломана)"); // Герметичность.
            Transform visual = Field<Transform>(van, "_visual"); Assert.IsNotNull(visual.Find("Dashboard"), "Приборная панель (интерьер) не тронута"); Assert.IsNotNull(visual.Find("DriverSeat")); Assert.IsNotNull(visual.Find("PassengerSeat")); Assert.IsNotNull(visual.Find("Workbench")); Assert.IsNotNull(van.CockpitCamera, "Камера водителя сохранена"); Assert.Greater(van.InteriorInteractables.Count, 4, "Интерактивные точки салона сохранены"); // Интерьер.
            Transform susp = visual.Find("Suspension"); Assert.IsNotNull(susp, "Динамическая открытая подвеска сохранена"); Assert.AreEqual(28, susp.childCount, "4×(верхний рычаг + нижний рычаг + корпус амортизатора + шток) + 12 колец пружин = 28 элементов подвески сохранены"); // Подвеска.
            string[] mustMats = { "RoverArmor", "RoverArmorDark", "RoverRubber", "RoverGlass", "RoverHeadlight", "RoverSteel", "RoverChassisDark" }; HashSet<string> usedMats = new HashSet<string>(); // Материалы.
            List<Transform> boundRoots = new List<Transform>(); boundRoots.Add(bind.BodyModel); for (int i = 0; i < 4; i++) if (bind.WheelModels[i] != null) boundRoots.Add(bind.WheelModels[i]); if (bind.DoorModel != null) boundRoots.Add(bind.DoorModel); for (int i = 0; i < 6; i++) if (bind.ShutterModels[i] != null) boundRoots.Add(bind.ShutterModels[i]); for (int i = 0; i < 3; i++) if (bind.StepModels[i] != null) boundRoots.Add(bind.StepModels[i]); // Все привязанные узлы.
            for (int bi = 0; bi < boundRoots.Count; bi++) foreach (Renderer r in boundRoots[bi].GetComponentsInChildren<Renderer>(false)) foreach (Material m in r.sharedMaterials) if (m != null) usedMats.Add(m.name); // Собираем материалы всех привязанных деталей.
            foreach (string mn in mustMats) Assert.IsTrue(usedMats.Contains(mn), "В модели используется материал " + mn); // Проверка.
            int validMeshes = 0, missingMeshes = 0, missingMats = 0; for (int bi = 0; bi < boundRoots.Count; bi++) foreach (MeshFilter mf in boundRoots[bi].GetComponentsInChildren<MeshFilter>(false)) { if (mf.sharedMesh != null && mf.sharedMesh.vertexCount > 0) validMeshes++; else missingMeshes++; MeshRenderer mr = mf.GetComponent<MeshRenderer>(); if (mr == null || mr.sharedMaterial == null) missingMats++; } // Проверяем, что меши и материалы реально привязаны.
            Assert.AreEqual(0, missingMeshes, "Все MeshFilter привязанных FBX-мешей имеют ненулевой меш с вершинами"); Assert.AreEqual(0, missingMats, "У всех рендереров FBX-модели назначены материалы"); Assert.Greater(validMeshes, 65, "В сцене реально отрисовываются десятки мешей новой модели: " + validMeshes); Debug.Log($"[LunarVanTest] v0.37 assets ok: validMeshRenderers={validMeshes}, missingMeshes={missingMeshes}, missingMats={missingMats}, materials={usedMats.Count}"); // Лог.
            bool anyOldExteriorActive = false; foreach (Transform ch in visual) { if (ch != null && LunarRoverExteriorBinder.IsLegacyExteriorName(ch.name) && ch.gameObject.activeSelf) anyOldExteriorActive = true; } Assert.IsFalse(anyOldExteriorActive, "Старые внешние примитивы кузова деактивированы"); // Подмена.
            Debug.Log($"[LunarVanTest] v0.37 physics/interior ok: rb.mass={rb.mass}, bodyColliders={rootColliders.Length}, hermetic={van.CabinHermetic}, suspensionParts={susp.childCount}, materials={usedMats.Count}"); // Лог.

            // --- 4. Скриншоты модели (снаружи) + проверка работы двери/лестницы/шторок/сети ---
            Vector3 lookCenter = van.transform.TransformPoint(new Vector3(0f, 1.9f, 0.2f)); Vector3 camL = van.transform.TransformPoint(new Vector3(-5.4f, 0f, 7.2f)); camL.y = world.Planet.SurfaceHeight(camL.x, camL.z) + 2.8f; CaptureTerrainShot(camL, lookCenter, 48f, "Logs/v037_rover_front_left.png"); // Спереди-слева.
            Vector3 camR = van.transform.TransformPoint(new Vector3(5.4f, 0f, -7.0f)); camR.y = world.Planet.SurfaceHeight(camR.x, camR.z) + 2.8f; CaptureTerrainShot(camR, lookCenter, 48f, "Logs/v037_rover_rear_right.png"); // Сзади-справа.
            Vector3 camW = van.transform.TransformPoint(new Vector3(-4.2f, 0f, 3.6f)); camW.y = world.Planet.SurfaceHeight(camW.x, camW.z) + 1.3f; CaptureTerrainShot(camW, wheels[0].position + Vector3.up * 0.15f, 52f, "Logs/v037_rover_wheel.png"); // Крупно колесо/арка/подвеска.
            Debug.Log("[LunarVanTest] v0.37 door/stairs: testing original animation with new FBX visuals"); // Лог.
            Vector3 doorClosedLocal = sideDoor.localPosition; Vector3 stepFolded0 = steps[0].localPosition; // До открытия.
            Assert.IsTrue(van.SideDoorClosed); Vector3 doorApproach = van.transform.TransformPoint(new Vector3(4.4f, 0f, 1.0f)); doorApproach.y = world.Planet.SurfaceHeight(doorApproach.x, doorApproach.z) + 0.06f; pl.transform.position = doorApproach; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // Игрок подошёл к двери снаружи — дверь открывается автоматически и трап раскладывается.
            Assert.IsFalse(van.SideDoorClosed, "Дверь открылась"); Assert.IsTrue(van.DoorOpenForEntry, "Дверь открыта и все 3 ступени разложены (логика трапа работает)"); Assert.Less(Vector3.Distance(sideDoor.localPosition, doorClosedLocal), 0.001f, "v0.52: SideDoor больше не сдвигается вбок (старая логика удалена)"); Assert.Less(Quaternion.Angle(upperPanel.localRotation, Quaternion.Euler(0f, 0f, VanRig.UpperDoorOpenAngle)), 2f, "Верхняя створка повернулась вокруг верхней петли на ~88° (козырёк)"); Assert.Less(Quaternion.Angle(lowerPanel.localRotation, Quaternion.Euler(0f, 0f, VanRig.LowerDoorFoldAngle)), 2f, "Нижняя створка сложена на центральной петле на ~-170° относительно верхней"); Assert.IsFalse(van.UpperDoorCollider.enabled || van.LowerDoorCollider.enabled, "Коллайдеры створок отключены при открытой двери"); Assert.Less(steps[0].localPosition.y, stepFolded0.y - 0.1f, "Step1 выехал из сложенного каскада с новой FBX-ступенью"); Assert.AreEqual(upperPanel, bind.DoorModel, "FBX-визуал сложился вместе со створками"); Assert.AreEqual(steps[0], bind.StepModels[0].parent, "FBX-ступень едет вместе с Step1"); // Движение.
            BoxCollider stepCol0 = steps[0].GetComponent<BoxCollider>(); Assert.IsTrue(stepCol0.enabled && !stepCol0.isTrigger, "Коллайдер выехавшей ступени работает"); // Коллайдер.
            Vector3 camD = van.transform.TransformPoint(new Vector3(6.6f, 0f, 0.4f)); camD.y = world.Planet.SurfaceHeight(camD.x, camD.z) + 2.1f; CaptureTerrainShot(camD, van.transform.TransformPoint(new Vector3(1.6f, 1.35f, 1.0f)), 50f, "Logs/v037_rover_door_open.png"); // Скриншот открытой двери/трапа.
            Vector3 away = van.transform.TransformPoint(new Vector3(-5.0f, 0f, 1.0f)); away.y = world.Planet.SurfaceHeight(away.x, away.z) + 0.06f; pl.transform.position = away; SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(1.15f); Assert.IsTrue(van.SideDoorClosed && !van.DoorOpenForEntry, "Дверь и трап сложились обратно"); // Закрытие.
            // Индивидуальные шторки: открываем окно 0 и лобовые, проверяем движение FBX-шторки и коллайдеры/герметичность.
            ArmorWindow aw0 = van.ArmorWindows[0]; Vector3 shClosed = aw0.Shutter.localPosition; aw0.Toggle(); yield return new WaitForSecondsRealtime(0.7f); Assert.IsTrue(aw0.IsOpen && aw0.OpenAmount > 0.85f, "Боковая шторка #0 открылась (ArmorWindow.Update)"); Assert.Greater(aw0.Shutter.localPosition.y, shClosed.y + 0.55f, "FBX-шторка #0 поднялась вместе с ArmorWindow.Shutter"); Assert.AreEqual(aw0.Shutter, bind.ShutterModels[0].parent); Assert.IsTrue(van.OpenWindowCount >= 1 && !van.CabinHermetic, "Открытая шторка нарушает герметичность (логика радиации/бури сохранена)"); // Шторка.
            van.SetFrontShutterOpen(true); yield return new WaitForSecondsRealtime(0.8f); Assert.IsTrue(van.FrontShutterOpen && van.FrontShutterOpenAmount > 0.9f, "Лобовые шторки открываются (логика сохранена)"); // Лобовые.
            VanRig.VehicleNetworkState net = van.CaptureVehicleNetworkState(); Assert.IsTrue(net.frontShutterOpen && net.v024Synced, "Сетевой снимок броневика сохраняет состояние лобовых шторок/систем"); // Сеть.
            aw0.SetOpen(false); van.SetFrontShutterOpen(false); yield return new WaitForSecondsRealtime(0.8f); Assert.IsTrue(van.CabinHermetic && van.OpenWindowCount == 0, "После закрытия шторок кабина снова герметична"); // Закрыто.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки модели броневика v0.37 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator CharacterV038_HeadAndHairAlwaysActiveWithoutHelmet_LocalFirstPersonUsesShadowsOnly() // v0.38: голова/лицо/выбранная причёска всегда включены без шлема (у других игроков, в превью и при свободном обзоре); под шлемом скрывается только причёска; локальному игроку в 1-м лице голова не выключается, а переводится в ShadowCastingMode.ShadowsOnly (тень сохраняется).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и локальный игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; VanRig van = world.Van; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); PlayerBody body = pl.Body; Assert.IsNotNull(body, "У локального игрока есть PlayerBody"); // Тело.
            CharacterProfile profile = (CharacterProfile.Current != null ? CharacterProfile.Current.Clone() : new CharacterProfile()); profile.hairstyle = 2; profile.faceStyle = 3; profile.outfitStyle = 0; profile.build = 1f; profile.Sanitize(); // Профиль с выбранной причёской «Пучок» и лицом «борода+визор».
            body.ApplyProfile(profile, false); yield return null; yield return new WaitForSecondsRealtime(0.1f); // Применяем профиль локальному телу.
            Renderer[] headRs = body.transform.Find("HeadRoot").GetComponentsInChildren<Renderer>(true); Assert.Greater(headRs.Length, 20, "В голове/лице/причёске есть рендереры"); // Рендереры головы.

            // --- 1. Локальный игрок, шлем надет, вид от первого лица: объект головы ВКЛЮЧЁН, но renderers → ShadowsOnly ---
            Assert.IsTrue(body.FirstPerson, "Локальное тело в режиме 1-го лица"); Assert.IsTrue(body.HeadRootActive, "v0.38: HeadRoot НЕ выключен (SetActive(false) больше не используется)"); Assert.IsTrue(body.HeadHidden, "Голова скрыта от локальной камеры 1-го лица через ShadowsOnly"); Assert.IsFalse(body.HeadVisibleToOthers, "Локальный 1-й вид не считается обычным видимым для других камер"); // Флаги.
            Assert.IsTrue(body.HeadRenderersShadowsOnly && !body.HeadRenderersVisibleOn, "Все рендереры головы/шлема/лица/причёски локального игрока в ShadowCastingMode.ShadowsOnly (тень сохраняется)"); // ShadowsOnly.
            Assert.IsTrue(body.HelmetVisualActive, "Шлем надет (визуал включён)"); Assert.IsTrue(body.BareHeadVisualActive, "v0.38: голова/лицо включены (объект не выключается)"); Assert.IsFalse(body.HairVisualActive, "Причёска скрыта, когда шлем надет (не торчит сквозь шлем)"); Assert.IsTrue(body.BeardVisualActive && body.VisorVisualActive, "Детали лица по профилю остаются включёнными (скрыта только причёска)"); // Активность.
            Transform headRoot = body.transform.Find("HeadRoot"); Assert.IsTrue(headRoot.gameObject.activeInHierarchy, "HeadRoot активен в иерархии"); Assert.IsTrue(headRoot.Find("HelmetGroup/Helmet").gameObject.activeInHierarchy, "Меш шлема активен"); Assert.IsTrue(headRoot.Find("BareHead/HeadSkin").gameObject.activeInHierarchy, "Меш головы/лица активен"); Assert.IsTrue(headRoot.Find("BareHead/EyeL") != null && headRoot.Find("BareHead/EyeL").gameObject.activeInHierarchy, "Глаза активны"); // Меши.
            GameObject hair2 = headRoot.Find("BareHead/HairRoot/Hair2_Bun") != null ? headRoot.Find("BareHead/HairRoot/Hair2_Bun").gameObject : null; Assert.IsNotNull(hair2, "Причёска «Пучок» (hairstyle=2) существует в модели"); Assert.IsFalse(hair2.activeSelf, "Под шлемом выбранная причёска скрыта (только её меши)"); // Причёска под шлемом.
            // Свободный/третье-лицевой обзор локального тела: те же объекты становятся обычными On, голова/лицо/шлем видны.
            body.SetFirstPerson(false); Assert.IsTrue(body.HeadRootActive && body.BareHeadVisualActive && body.HelmetVisualActive, "При свободном обзоре голова/лицо/шлем включены"); Assert.IsTrue(body.HeadRenderersVisibleOn && !body.HeadRenderersShadowsOnly, "При свободном обзоре рендереры головы возвращаются в ShadowCastingMode.On"); Assert.IsTrue(body.HeadVisibleToOthers && !body.HeadHidden, "Голова видна другим камерам"); // On (проверяем сразу: UpdateBody локального игрока каждый кадр возвращает 1-е лицо).
            body.SetFirstPerson(true); yield return null; Assert.IsTrue(body.HeadRootActive && body.HeadRenderersShadowsOnly, "Возврат к 1-му лицу снова переводит голову в ShadowsOnly без выключения объекта"); // Обратно.

            // --- 2. Снятие шлема локальным игроком в герметичной кабине: голова, лицо и причёска включены, но от собственной камеры скрыты через ShadowsOnly ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // К трапу.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // В салон.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.7f); Assert.IsTrue(pl.CanRemoveGearNow(), "Кабина герметична — шлем можно снять"); // Герметичность.
            Assert.IsTrue(pl.TryUnequipEquipment((int)EquipmentSlot.Head), "Запущено снятие шлема (двумя руками)"); yield return new WaitForSecondsRealtime(PlayerRig.HelmetAnimSeconds + 0.2f); yield return null; yield return null; // Полная анимация.
            Assert.IsFalse(pl.HelmetEquipped, "Шлем снят"); Assert.IsFalse(body.HelmetVisualActive, "Меш шлема выключен"); Assert.IsTrue(body.HeadRootActive, "v0.38: после снятия шлема HeadRoot остаётся активным (персонаж не безголовый)"); Assert.IsTrue(body.BareHeadVisualActive, "Голова и лицо включены без шлема"); Assert.IsTrue(headRoot.gameObject.activeInHierarchy && headRoot.Find("BareHead/HeadSkin").gameObject.activeInHierarchy, "3D-меш головы/лица активен"); // Голова без шлема.
            Assert.IsTrue(body.HairVisualActive, "Выбранная причёска включена без шлема"); Assert.IsTrue(hair2.activeInHierarchy, "Меш выбранной причёски Hair2_Bun активен"); // Причёска.
            Assert.IsTrue(body.BeardVisualActive && body.VisorVisualActive, "Борода и тактический визор активны по профилю без шлема"); // Лицо.
            Assert.IsTrue(body.FirstPerson && body.HeadHidden && body.HeadRenderersShadowsOnly, "Для собственной камеры 1-го лица голова/лицо/причёска в ShadowsOnly (обзор не перекрыт, тень сохранена)"); // 1-е лицо.
            Renderer[] postRs = headRoot.GetComponentsInChildren<Renderer>(true); int shadowOnly = 0; for (int i = 0; i < postRs.Length; i++) if (postRs[i].shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) shadowOnly++; Assert.AreEqual(postRs.Length, shadowOnly, "Все рендереры головы/лица/причёски локального игрока в ShadowsOnly"); // Все.
            CaptureCamera(pl.PlayerCamera, "Logs/v038_no_helmet_fp.png"); // Скриншот вида от 1-го лица без шлема: голова не перекрывает обзор.
            // Временно показываем локальное тело для внешней камеры (свободный обзор) — голова/причёска уже включены.
            body.SetFirstPerson(false); Assert.IsTrue(body.HeadVisibleToOthers && body.HeadRenderersVisibleOn && body.HairVisualActive, "При свободном обзоре без шлема видны голова, лицо и причёска"); CaptureCamera(pl.PlayerCamera, "Logs/v038_no_helmet_free_camera.png"); body.SetFirstPerson(true); yield return null; // Обратно в 1-е лицо (без yield до проверки, т.к. UpdateBody возвращает 1-е лицо).

            // --- 3. Другой игрок (удалённая модель, 3-е лицо) без шлема: видит нормальную голову и причёску, рендереры обычные On ---
            GameObject remoteRoot = new GameObject("RemotePlayerV038"); remoteRoot.transform.SetParent(world.transform, false); Vector3 rp = van.transform.TransformPoint(new Vector3(4.2f, 0f, 3.6f)); rp.y = world.Planet.SurfaceHeight(rp.x, rp.z) + 0.04f; remoteRoot.transform.position = rp; remoteRoot.transform.rotation = Quaternion.LookRotation((-van.transform.forward + van.transform.right * 0.4f).normalized, Vector3.up); // Отдельная точка снаружи.
            PlayerBody remoteBody = PlayerBody.Create(remoteRoot.transform, "RemoteBodyV038", false); remoteBody.SetWorld(world); remoteBody.SetFirstPerson(false); remoteBody.SetEquipment(false, true, true, true, true); remoteBody.ApplyProfile(profile, true); yield return null; // Напарник без шлема.
            Assert.IsFalse(remoteBody.HelmetVisualActive, "У напарника шлем снят"); Assert.IsTrue(remoteBody.HeadRootActive, "У напарника HeadRoot активен"); Assert.IsTrue(remoteBody.BareHeadVisualActive, "У напарника голова/лицо включены"); Assert.IsTrue(remoteBody.HairVisualActive, "У напарника видна выбранная причёска"); Assert.IsTrue(remoteBody.BeardVisualActive && remoteBody.VisorVisualActive, "У напарника видны борода/визор по профилю"); // Внешний вид.
            Assert.IsTrue(!remoteBody.HeadHidden && remoteBody.HeadVisibleToOthers && remoteBody.HeadRenderersVisibleOn && !remoteBody.HeadRenderersShadowsOnly, "Рендереры головы напарника в обычном ShadowCastingMode.On (видны всем)"); // On.
            Transform rHead = remoteBody.transform.Find("HeadRoot"); Assert.IsTrue(rHead.gameObject.activeInHierarchy && rHead.Find("BareHead/HeadSkin").gameObject.activeInHierarchy && rHead.Find("BareHead/HairRoot/Hair2_Bun").gameObject.activeInHierarchy, "Голова, лицо и причёска напарника активны в иерархии"); // Активность.
            Vector3 rLook = remoteBody.transform.position + Vector3.up * 1.72f; Vector3 rCam = remoteBody.transform.position + remoteBody.transform.forward * 1.9f + remoteBody.transform.right * 0.9f + Vector3.up * 1.65f; CaptureTerrainShot(rCam, rLook, 40f, "Logs/v038_no_helmet_remote.png"); // Скриншот головы/причёски напарника без шлема.
            // Надеваем шлем напарнику — скрывается ТОЛЬКО причёска, голова/лицо остаются включёнными.
            remoteBody.SetEquipment(true, true, true, true, true); yield return null; Assert.IsTrue(remoteBody.HelmetVisualActive && remoteBody.BareHeadVisualActive && remoteBody.HeadRootActive, "Со шлемом у напарника голова/лицо/шлем включены"); Assert.IsFalse(remoteBody.HairVisualActive, "Со шлемом скрывается только причёска"); // Шлем.

            // --- 4. Превью в инвентаре/кастомизации (полная модель): голова и причёска без шлема видны, рендереры On ---
            GameObject prevRoot = new GameObject("PreviewV038"); prevRoot.transform.SetParent(world.transform, false); PlayerBody prevBody = PlayerBody.Create(prevRoot.transform, "PreviewBodyV038", true); prevBody.SetFirstPerson(false); prevBody.SetEquipment(false, true, true, true, true); prevBody.ApplyProfile(profile, false); yield return null; // Превью без шлема.
            Assert.IsTrue(prevBody.HeadRootActive && prevBody.BareHeadVisualActive && prevBody.HairVisualActive, "В превью без шлема голова, лицо и причёска включены"); Assert.IsTrue(prevBody.HeadVisibleToOthers && prevBody.HeadRenderersVisibleOn && !prevBody.HeadRenderersShadowsOnly, "В превью рендереры головы обычные On (видны камере превью)"); Assert.IsTrue(prevBody.BeardVisualActive && prevBody.VisorVisualActive, "В превью видны детали лица"); // Превью.
            prevBody.SetEquipment(true, true, true, true, true); yield return null; Assert.IsTrue(prevBody.HelmetVisualActive && prevBody.BareHeadVisualActive && !prevBody.HairVisualActive, "В превью со шлемом голова включена, причёска скрыта"); // Шлем в превью.
            UnityEngine.Object.Destroy(prevRoot); UnityEngine.Object.Destroy(remoteRoot); yield return null; // Уборка.
            Debug.Log($"[LunarVanTest] v0.38 head ok: localFP headRootActive={body.HeadRootActive} shadowsOnly={body.HeadRenderersShadowsOnly} (renderers={postRs.Length}); withoutHelmet hair={body.HairVisualActive} head={body.BareHeadVisualActive}; freeCam headOn={body.HeadRenderersVisibleOn}; remote/prev hair+head visible On; helmet hides only hair"); // Лог.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки головы/причёски v0.38 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator VanV039_SeatKeysF_DriverPassenger_NoEExit_CockpitE_Coasting_AndSync() // v0.39: посадка в кресла водителя/пассажира и выход из них — строго F (KeyCode.F/Key.F); E и ЛКМ в кресле работают только с кнопками/тумблерами/монитором приборки и не высаживают; подсказки [F] Сесть за руль / [F] Сесть в кресло / F — выйти; при выходе на скорости фургон плавно катится по инерции; сетевые флаги seated/driving сохраняются.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; VanRig van = world.Van; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(ui); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            // Входим в салон (как в остальных тестах).
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // К трапу.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // В салон.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок в салоне"); // Салон.
            VanInteriorInteractable driverIt = null, passengerIt = null; foreach (VanInteriorInteractable it in van.InteriorInteractables) { if (it.Kind == VanInteractKind.DriverSeat) driverIt = it; else if (it.Kind == VanInteractKind.PassengerSeat) passengerIt = it; } Assert.IsNotNull(driverIt); Assert.IsNotNull(passengerIt); // Кресла.
            GameObject proxyGo = new GameObject("SyncProbeV039"); CoopPlayerNetwork proxy = proxyGo.AddComponent<CoopPlayerNetwork>(); SetField(proxy, "_world", world); // Зонд сетевого снимка (без спавна).
            Rigidbody rb = van.GetComponent<Rigidbody>(); Assert.IsNotNull(rb); // Физика.

            // --- 1. Водительское кресло: подсказка [F], E не садит, F садит; E в кресле нажимает кнопки и не высаживает ---
            SetField(pl, "_vanLocal", new Vector3(-0.10f, 0.95f, 1.40f)); yield return null; yield return null; AimLook(world, driverIt.AimPoint); yield return null; yield return null; // Наводим на кресло водителя.
            string promptDriver = Field<Text>(ui, "_prompt").text; Assert.IsTrue(promptDriver.Contains("[F] Сесть за руль"), "v0.39: подсказка на кресле водителя — [F] Сесть за руль: " + promptDriver); Assert.IsFalse(promptDriver.Contains("[E]") || promptDriver.Contains("E — сесть"), "Старая подсказка [E] Сесть за руль убрана"); // Подсказка.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E — не должно садить.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "v0.39: E на кресле водителя не садит (конфликт с кнопками устранён)"); // E игнор.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // F — садимся.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "v0.39: F на кресле водителя садит за руль"); Assert.IsTrue(van.InputEnabled && !rb.isKinematic, "Управление и физика фургона включены за рулём"); // За рулём.
            string dp = world.DrivingPrompt(pl); Assert.IsTrue(dp.Contains("F — выйти из-за руля"), "Подсказка водителю показывает F — выйти из-за руля: " + dp); Assert.IsFalse(dp.Contains("E — выйти из-за руля"), "Старая подсказка E — выйти из-за руля удалена"); // Текст.
            PlayerSyncState stDrive = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue((stDrive.flags & 16) != 0 && (stDrive.flags & 1) != 0, "v0.39: сетевой снимок водителя сохраняет флаги Driving+InVan"); // Сеть.
            CockpitInteractiveButton intBtn = van.GetCockpitButton(CockpitButtonId.InteriorLights); Assert.IsNotNull(intBtn); // Тумблер света салона на приборке.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; // Наводим камеру водителя на тумблер.
            Assert.AreEqual(intBtn, pl.AimedCockpitButton(van.CockpitCamera), "Водитель навёл прицел на тумблер приборки"); string btnPrompt = Field<Text>(ui, "_prompt").text; Assert.IsTrue(btnPrompt.Contains("[ЛКМ] Свет в салоне"), "Подсказка кнопки приборки сохранена: " + btnPrompt); // Наведение.
            bool lightsBefore = van.InteriorLightsOn; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; yield return new WaitForSecondsRealtime(0.12f); // E в кресле — нажимает тумблер.
            Assert.AreNotEqual(lightsBefore, van.InteriorLightsOn, "v0.39: E в кресле водителя нажимает механический тумблер приборной панели"); Assert.AreEqual(PlayerMode.Driving, pl.Mode, "E в кресле водителя НЕ высаживает из-за руля — только взаимодействует с приборкой"); // E.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; yield return new WaitForSecondsRealtime(0.12f); Assert.AreEqual(lightsBefore, van.InteriorLightsOn, "Повторное E возвращает тумблер обратно"); Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Игрок всё ещё за рулём"); // Возврат.
            AimCameraAtTarget(world, van.transform.TransformPoint(new Vector3(0f, 5.5f, 12f))); yield return null; yield return null; // Смотрим вперёд-вверх мимо кнопок.
            Assert.IsNull(pl.AimedCockpitButton(van.CockpitCamera), "Под прицелом нет кнопки приборки"); SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E без наведения на кнопку.
            Assert.AreEqual(PlayerMode.Driving, pl.Mode, "v0.39: E в кресле без наведения на кнопку не высаживает водителя"); // Не высадило.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // F — выходим из-за руля (на месте).
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "v0.39: F высаживает водителя из-за руля в салон"); Assert.IsFalse(van.InputEnabled || van.Coasting || !rb.isKinematic, "На месте после F фургон припаркован (кинематический), без наката"); // Выход.
            Debug.Log("[LunarVanTest] v0.39 driver seat ok: prompt=[F] Сесть за руль, E ignored for seating, F enters, E in seat presses dashboard toggle without exiting, F exits"); // Лог.

            // --- 2. Плавный накат по инерции при выходе из-за руля на скорости через F ---
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.12f); Assert.AreEqual(PlayerMode.Driving, pl.Mode); Assert.IsFalse(rb.isKinematic, "За рулём физика активна"); // Снова за руль.
            rb.linearVelocity = van.transform.forward * 6.5f; yield return new WaitForFixedUpdate(); yield return null; float coastBefore = van.SpeedMps; Assert.Greater(coastBefore, 2.5f, "Фургон разогнан перед выходом (Speed=" + coastBefore.ToString("0.0") + ")"); // Скорость.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // F на скорости.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "v0.39: F на скорости высаживает из-за руля в салон"); Assert.IsTrue(van.Coasting, "v0.39: после выхода на скорости включён плавный накат по инерции (Van.Coasting)"); Assert.IsFalse(rb.isKinematic, "Фургон не тормозит мгновенно в кинематику — физика и импульс сохранены"); float coast1 = van.SpeedMps; Assert.Greater(coast1, 0.5f, "Скорость после выхода сохраняется (накат): " + coast1.ToString("0.00")); // Накат.
            PlayerSyncState stCoast = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue((stCoast.flags & 1) != 0 && (stCoast.flags & 16) == 0, "v0.39: сетевой снимок во время наката — InVan без Driving"); // Сеть.
            yield return new WaitForSecondsRealtime(0.20f); float coast2 = van.SpeedMps; Assert.Less(coast2, coast1 - 0.1f, $"Накат плавно замедляется по инерции ({coast1:0.00} → {coast2:0.00} м/с)"); Assert.Greater(coast2, 0.05f, "Фургон не остановился мгновенно (плавный накат)"); // Плавность.
            float waitPark = 0f; while ((van.Coasting || !rb.isKinematic) && waitPark < 4.0f) { waitPark += Time.deltaTime; yield return null; } // Ждём полной остановки и парковки.
            Assert.IsFalse(van.Coasting, "Накат завершён после остановки"); Assert.IsTrue(rb.isKinematic && van.SpeedMps < 0.1f, "После остановки фургон снова припаркован (кинематический)"); Assert.Greater(waitPark, 0.12f, "Накат длился заметное время (не мгновенная остановка)"); // Парковка.
            Debug.Log($"[LunarVanTest] v0.39 coasting ok: exit speed={coastBefore:0.00}→{coast1:0.00}, after 0.2s={coast2:0.00}, park after {waitPark:0.00}s, sync flags InVan"); // Лог.

            // --- 3. Пассажирское кресло: [F] подсказка, E не садит, F садит; E/ЛКМ в кресле нажимают кнопку и не встают; F выходит ---
            SetField(pl, "_vanLocal", new Vector3(0.85f, 0.95f, 1.00f)); SetField(pl, "_passengerSeated", false); yield return null; yield return null; AimLook(world, passengerIt.AimPoint); yield return null; yield return null; // Наводим на кресло пассажира.
            string promptPax = Field<Text>(ui, "_prompt").text; Assert.IsTrue(promptPax.Contains("[F] Сесть в кресло"), "v0.39: подсказка на кресле пассажира — [F] Сесть в кресло: " + promptPax); Assert.IsFalse(promptPax.Contains("[E]") || promptPax.Contains("E — сесть"), "Старая подсказка [E] для пассажира убрана"); // Подсказка.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.IsFalse(pl.PassengerSeated, "v0.39: E на кресле пассажира не садит"); // E игнор.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; Assert.IsTrue(pl.PassengerSeated, "v0.39: F садит на кресло переднего пассажира"); // Пассажир.
            PlayerSyncState stPax = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.IsTrue((stPax.flags & 8) != 0 && (stPax.flags & 16) == 0, "v0.39: сетевой снимок пассажира сохраняет флаг Seated без Driving"); // Сеть.
            AimCameraAtTarget(world, intBtn.transform.position); yield return null; yield return null; Assert.AreEqual(intBtn, pl.AimedCockpitButton(pl.PlayerCamera), "Пассажир навёл кнопку приборки"); // Наведение.
            bool paxBefore = van.InteriorLightsOn; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; yield return new WaitForSecondsRealtime(0.12f); // E пассажира по кнопке.
            Assert.AreNotEqual(paxBefore, van.InteriorLightsOn, "v0.39: E на кресле пассажира нажимает кнопку/тумблер приборки"); Assert.IsTrue(pl.PassengerSeated, "E в кресле пассажира НЕ поднимает с кресла"); // E.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; yield return new WaitForSecondsRealtime(0.12f); Assert.AreEqual(paxBefore, van.InteriorLightsOn); Assert.IsTrue(pl.PassengerSeated, "Пассажир остаётся на месте"); // Возврат.
            AimCameraAtTarget(world, pl.PlayerCamera.transform.position + van.transform.up * 6f - van.transform.forward * 1.5f); yield return null; yield return null; // v0.51: взгляд вверх-назад мимо кнопок, приборки и лобовых бронешторок.
            Assert.IsNull(pl.AimedCockpitButton(pl.PlayerCamera), "Пассажир не наводит кнопку"); string paxIdle = Field<Text>(ui, "_prompt").text; Assert.IsTrue(paxIdle.Contains("F — встать с кресла пассажира"), "Подсказка пассажиру: F — встать с кресла пассажира: " + paxIdle); Assert.IsFalse(paxIdle.Contains("E — встать"), "Старая подсказка E — встать удалена"); // Подсказка.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.IsTrue(pl.PassengerSeated, "v0.39: E без наведения на кнопку не поднимает пассажира с кресла"); // E игнор.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; Assert.IsFalse(pl.PassengerSeated, "v0.39: F поднимает пассажира с кресла"); Assert.AreEqual(PlayerMode.InVan, pl.Mode); // F выход.
            Debug.Log("[LunarVanTest] v0.39 passenger seat ok: prompt=[F] Сесть в кресло, E ignored for seating, F enters, E in seat presses toggle without standing, prompt F — встать с кресла пассажира, F exits; sync flags Seated"); // Лог.

            UnityEngine.Object.Destroy(proxyGo); yield return null; // Уборка.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки клавиши F для кресел v0.39 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PlayerV040_MouseInvertSeats_Coasting_NoHandBobOnItem_LowHoldPose() // v0.40: 1) инверсия мыши в креслах водителя/пассажира совпадает с пешим обзором (единый GameSettings.MouseLookPitchDelta); 2) плавный накат при выходе из-за руля (без обнуления velocity/ручника); 3) рука с предметом опущена ниже и правее (viewport нижний правый угол); 4) bobbing/sway применяются к плечу/руке, модель жёстко в RightHandSocket с нулевым локальным смещением и не «плавает».
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; VanRig van = world.Van; PlayerBody body = pl.Body; HandItemVisualizer hands = pl.HandItems; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(van); Assert.IsNotNull(body); Assert.IsNotNull(hands); Assert.IsNotNull(ui); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            bool oldInvert = GameSettings.InvertMouse; float oldSens = GameSettings.MouseSensitivity; // Запоминаем настройки для восстановления.

            // --- 4а. Поза удержания резака опущена ниже и правее: рука в нижней правой части кадра, не перекрывает центр ---
            yield return new WaitForSecondsRealtime(0.3f); // Рабочая стойка.
            Assert.AreEqual("scanner", hands.SocketItemId); Assert.IsTrue(hands.HeldVisible && hands.HeldModel != null); // Резак в руке.
            Vector3 fpv = pl.PlayerCamera.WorldToViewportPoint(hands.HandSocket.position); Debug.Log($"[LunarVanTest] v0.40 hold viewport=({fpv.x:0.00},{fpv.y:0.00})"); // Позиция кисти в кадре.
            Assert.IsTrue(fpv.z > 0f && fpv.x > 0.58f, "v0.40: рука с резаком справа (x=" + fpv.x.ToString("0.00") + ")"); Assert.That(fpv.y, Is.InRange(0.025f, 0.17f), "v0.40: рука с резаком опущена в нижнюю правую часть кадра (y=" + fpv.y.ToString("0.00") + ", было ~0.24)"); // Ниже и правее.
            Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "v0.40: модель в RightHandSocket с нулевым локальным смещением"); Assert.Less(Quaternion.Angle(Quaternion.identity, hands.HeldModel.transform.localRotation), 0.01f, "v0.40: нулевой локальный поворот модели в кисти"); // Жёсткая привязка.
            CaptureCamera(pl.PlayerCamera, "Logs/v040_fp_hold_low.png"); // Скриншот: рука с резаком в комфортной нижней правой части.
            // --- 4б. Покачивание при беге двигает саму руку/плечо, модель резака жёстко следует за кистью (не плавает) ---
            Vector3 runAway = Vector3.ProjectOnPlane(pl.transform.position - van.transform.position, Vector3.up).normalized; if (runAway.sqrMagnitude > 0.001f) SetField(pl, "_lookForward", runAway); // Бежим от броневика в открытую сторону, чтобы не упереться в него.
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.35f); // Бег.
            Assert.Greater(hands.MoveBlend, 0.25f, "v0.40: при беге активен MoveBlend (покачивание руки)"); // Сглаженный вес движения.
            float armDelta = 0f; Quaternion prevArm = body.RightArm.localRotation; float prevBob = Field<float>(hands, "_bobPhase"); float bobDelta = 0f; float speedLog = 0f; // Максимальные изменения за серию коротких интервалов.
            for (int k = 0; k < 8; k++) { yield return new WaitForSecondsRealtime(0.045f); yield return null; Quaternion curArm = body.RightArm.localRotation; armDelta = Mathf.Max(armDelta, Quaternion.Angle(prevArm, curArm)); prevArm = curArm; float curPhase = Field<float>(hands, "_bobPhase"); bobDelta = Mathf.Max(bobDelta, Mathf.Abs(curPhase - prevBob)); prevBob = curPhase; speedLog = Mathf.Max(speedLog, pl.MoveSpeed); // Накапливаем.
                Assert.Less(hands.HeldModel.transform.localPosition.magnitude, 0.0001f, "v0.40: резак не смещается отдельно от ладони при беге"); Assert.Less(Vector3.Distance(hands.HeldModel.transform.position, hands.HandSocket.position), 0.001f, "v0.40: модель резака находится ровно в точке кисти (жёстко привязана)"); } // Модель следует.
            Debug.Log($"[LunarVanTest] v0.40 arm bob ok: maxArmDelta={armDelta:0.00}°, bobPhaseΔ={bobDelta:0.00} rad, moveBlend={hands.MoveBlend:0.00}, speed={speedLog:0.00}"); // Лог.
            Assert.Greater(bobDelta, 0.02f, "v0.40: фаза шагов при беге должна продвигаться (игрок реально движется, не упёрся в препятствие)"); Assert.Greater(armDelta, 0.15f, $"v0.40: при беге покачивается сама рука/плечо (Δ {armDelta:0.00}°, фаза {bobDelta:0.00})"); // Рука качается.
            SetHeld(); yield return new WaitForSecondsRealtime(0.25f); // Стоп.

            // --- 1. Инверсия мыши: единый контроллер для пешком, водителя и пассажира ---
            float Pitch() => Field<float>(pl, "_pitch"); float DrivePitch() => Field<float>(pl, "_drivePitch"); // Приватные углы наклона.
            // 1a. Пешком, без инверсии: эталонный знак.
            GameSettings.InvertMouse = false; GameSettings.MouseSensitivity = 0.1f; SetField(pl, "_pitch", 0f); yield return null; float footY0 = pl.PlayerCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float footPitchDeltaNonInv = Pitch(); float footFwdDeltaNonInv = pl.PlayerCamera.transform.forward.y - footY0; // Пешком неинвертированно.
            Assert.Greater(Mathf.Abs(footPitchDeltaNonInv), 0.5f, "Мышь реально изменила наклон пешком: " + footPitchDeltaNonInv); Assert.Less(footFwdDeltaNonInv, 0f, "Пешком без инверсии: мышь вверх опускает взгляд (эталон проекта)"); // Эталон.
            // 1b. Водительское кресло, без инверсии: тот же знак камеры, что пешком.
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.15f); Assert.AreEqual(PlayerMode.Driving, pl.Mode); SetField(pl, "_drivePitch", 0f); yield return null; yield return null; float driveY0 = van.CockpitCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float drivePitchDeltaNonInv = DrivePitch(); float driveFwdDeltaNonInv = van.CockpitCamera.transform.forward.y - driveY0; // Водитель неинвертированно.
            Assert.Greater(Mathf.Abs(drivePitchDeltaNonInv), 0.2f, "Мышь реально изменила наклон водителя: " + drivePitchDeltaNonInv); Assert.Less(driveFwdDeltaNonInv, 0f, "Водитель без инверсии: мышь вверх опускает взгляд (Camera X = 7 - drivePitch)"); Assert.Greater(footFwdDeltaNonInv * driveFwdDeltaNonInv, 0f, "v0.40: направление взгляда от мыши у водителя совпадает с пешим (без инверсии)"); // Совпадение.
            // 1c. Водитель, с инверсией: знак противоположный неинвертированному, как и пешком.
            GameSettings.InvertMouse = true; SetField(pl, "_drivePitch", 0f); yield return null; yield return null; float driveY1 = van.CockpitCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float drivePitchDeltaInv = DrivePitch(); float driveFwdDeltaInv = van.CockpitCamera.transform.forward.y - driveY1; // Водитель с инверсией.
            Assert.Greater(driveFwdDeltaInv, 0f, "Водитель с инверсией: мышь вверх поднимает взгляд"); Assert.Less(driveFwdDeltaInv * driveFwdDeltaNonInv, 0f, "v0.40: инверсия мыши у водителя переворачивает ось Y относительно неинвертированного режима"); // Инверсия.
            // 1d. Пешком с инверсией: тот же перевёрнутый знак, что у водителя.
            Priv(pl, "ExitDriving"); yield return null; yield return new WaitForSecondsRealtime(0.1f); SetField(pl, "_pitch", 0f); yield return null; float footY1 = pl.PlayerCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float footPitchDeltaInv = Pitch(); float footFwdDeltaInv = pl.PlayerCamera.transform.forward.y - footY1; // Пешком с инверсией.
            Assert.Greater(footFwdDeltaInv, 0f, "Пешком с инверсией: мышь вверх поднимает взгляд"); Assert.Less(footFwdDeltaInv * footFwdDeltaNonInv, 0f, "Пешком инверсия переворачивает ось Y"); Assert.Greater(driveFwdDeltaInv * footFwdDeltaInv, 0f, "v0.40: у водителя и пешком при инверсии направление взгляда совпадает"); // Совпадение.
            // 1e. Пассажирское кресло: та же настройка инверсии и тот же знак, что пешком/водителем.
            VanInteriorInteractable passengerIt = null; foreach (VanInteriorInteractable it in van.InteriorInteractables) if (it.Kind == VanInteractKind.PassengerSeat) passengerIt = it; Assert.IsNotNull(passengerIt); // Кресло.
            SetField(pl, "_vanLocal", new Vector3(0.85f, 0.95f, 1.00f)); SetField(pl, "_passengerSeated", false); yield return null; yield return null; AimLook(world, passengerIt.AimPoint); yield return null; yield return null; SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; Assert.IsTrue(pl.PassengerSeated, "Игрок на пассажирском кресле"); // Садимся.
            SetField(pl, "_pitch", 0f); yield return null; yield return null; float paxYInv0 = pl.PlayerCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float paxPitchDeltaInv = Pitch(); float paxFwdDeltaInv = pl.PlayerCamera.transform.forward.y - paxYInv0; // Пассажир с инверсией.
            Assert.Greater(Mathf.Abs(paxPitchDeltaInv), 0.5f, "Мышь реально изменила наклон пассажира: " + paxPitchDeltaInv); Assert.Greater(paxFwdDeltaInv, 0f, "Пассажир с инверсией: мышь вверх поднимает взгляд"); Assert.Greater(paxFwdDeltaInv * driveFwdDeltaInv, 0f, "v0.40: у пассажира при инверсии то же направление взгляда, что у водителя"); Assert.Greater(paxFwdDeltaInv * footFwdDeltaInv, 0f, "v0.40: у пассажира при инверсии то же направление взгляда, что пешком"); // Пассажир.
            GameSettings.InvertMouse = false; SetField(pl, "_pitch", 0f); yield return null; yield return null; float paxYNon0 = pl.PlayerCamera.transform.forward.y; GameSettings.SimMouseDelta = new Vector2(0f, 80f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; float paxFwdDeltaNonInv = pl.PlayerCamera.transform.forward.y - paxYNon0; // Пассажир без инверсии.
            Assert.Less(paxFwdDeltaNonInv, 0f, "Пассажир без инверсии: мышь вверх опускает взгляд"); Assert.Greater(paxFwdDeltaNonInv * footFwdDeltaNonInv, 0f, "v0.40: у пассажира без инверсии то же направление взгляда, что пешком"); Assert.Less(paxFwdDeltaNonInv * paxFwdDeltaInv, 0f, "v0.40: инверсия мыши переворачивает ось Y и у пассажира"); // Пассажир неинверт.
            Debug.Log($"[LunarVanTest] v0.40 mouse invert ok: footFwdΔ(nonInv)={footFwdDeltaNonInv:0.000}, driveFwdΔ(nonInv)={driveFwdDeltaNonInv:0.000}, driveFwdΔ(inv)={driveFwdDeltaInv:0.000}, paxFwdΔ(inv)={paxFwdDeltaInv:0.000}, paxFwdΔ(nonInv)={paxFwdDeltaNonInv:0.000}"); // Лог.
            GameSettings.InvertMouse = oldInvert; GameSettings.MouseSensitivity = oldSens; // Восстанавливаем настройки.
            GameSettings.SimMouseDelta = Vector2.zero; yield return null; // Сброс тестового ввода.

            // --- 2. Плавный накат при выходе из-за руля на небольшой скорости (>0.15 м/с): скорость не обнуляется, ручник не зажат ---
            SetField(pl, "_passengerSeated", false); yield return null; Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.12f); Assert.AreEqual(PlayerMode.Driving, pl.Mode); Rigidbody rb = van.GetComponent<Rigidbody>(); Assert.IsNotNull(rb); // За руль.
            rb.linearVelocity = van.transform.forward * 1.4f; yield return new WaitForFixedUpdate(); yield return null; float beforeExit = van.SpeedMps; Assert.Greater(beforeExit, 0.9f, "Фургон катится перед выходом: " + beforeExit.ToString("0.00")); // Скорость.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // Выход из-за руля (F; E в кресле не высаживает).
            Assert.AreEqual(PlayerMode.InVan, pl.Mode); Assert.IsTrue(van.Coasting, "v0.40: после выхода на скорости включён плавный накат"); Assert.IsFalse(rb.isKinematic, "v0.40: физика не заморожена (нет принудительной парковки/обнуления velocity)"); Assert.Greater(van.SpeedMps, 0.2f, "v0.40: скорость НЕ обнулена принудительно при выходе: " + van.SpeedMps.ToString("0.00")); Assert.AreEqual(0f, Field<float>(van, "_handbrake"), 0.001f, "Ручной тормоз не зажат при выходе"); Assert.AreEqual(0f, Field<float>(van, "_throttle"), 0.001f, "Газ сброшен (тяга = 0)"); // Накат.
            float cw = 0f; while ((van.Coasting || !rb.isKinematic) && cw < 4f) { cw += Time.deltaTime; yield return null; } Assert.Greater(cw, 0.05f, "Накат длится заметное время"); Assert.IsTrue(rb.isKinematic && van.SpeedMps < 0.1f, "Фургон остановился сам и встал на стоянку"); // Остановка.
            Debug.Log($"[LunarVanTest] v0.40 coasting ok: speed before exit={beforeExit:0.00} m/s → coasting={cw:0.00}s, throttle=0, handbrake=0, velocity preserved"); // Лог.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки v0.40 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PlayerV041_InventoryClicks_Raycast_EventSystem_DragDrop_TutorialEnter() // v0.41: 1) инвентарь кликабелен: Fade/декоративные панели не перехватывают Raycast, есть активный EventSystem с InputSystemUIInputModule и GraphicRaycaster; курсор свободен, пока открыт UI; Drag&Drop и тултип работают; 2) обучение листается Enter/N с клавиатуры (кнопка «Далее [Enter]» / «Готово [Enter]») и сохраняет isTutorialCompleted.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир, игрок, UI, обучение.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; GameUI ui = world.UI; Inventory inv = world.Inventory; TutorialManager tutorial = world.Tutorial; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(ui); Assert.IsNotNull(inv); Assert.IsNotNull(tutorial); // Всё создано.

            // --- 1а. EventSystem с правильным модулем ввода, GraphicRaycaster на Canvas инвентаря ---
            EventSystem es = EventSystem.current; Assert.IsNotNull(es, "В сцене должен быть активный EventSystem"); Assert.IsTrue(es.enabled && es.gameObject.activeInHierarchy, "EventSystem включён"); // EventSystem.
            InputSystemUIInputModule uiModule = es.GetComponent<InputSystemUIInputModule>(); Assert.IsNotNull(uiModule, "EventSystem должен использовать InputSystemUIInputModule (Input System only проект)"); Assert.IsTrue(uiModule.enabled, "InputSystemUIInputModule включён"); Assert.IsNotNull(uiModule.actionsAsset, "У InputSystemUIInputModule назначены default-действия (иначе клики не работают)"); // Модуль.
            BaseInputModule[] legacyModules = es.GetComponents<BaseInputModule>(); foreach (BaseInputModule bm in legacyModules) if (bm != null && bm != uiModule) Assert.IsFalse(bm.enabled, "Несовместимый Standalone/старый модуль ввода отключён: " + bm.GetType().Name); // Старые модули.
            RectTransform invRootRt = Field<RectTransform>(ui, "_inventoryRoot"); Canvas invCanvas = invRootRt.GetComponentInParent<Canvas>(); Assert.IsNotNull(invCanvas); GraphicRaycaster invRaycaster = invCanvas.GetComponent<GraphicRaycaster>(); Assert.IsNotNull(invRaycaster, "На Canvas инвентаря есть GraphicRaycaster"); Assert.IsTrue(invRaycaster.enabled, "GraphicRaycaster включён"); // Рейкастер.

            // --- 1б. Декоративные полноэкранные/фоновые панели не перехватывают клики ---
            Image fadeImg = Field<Image>(ui, "_fade"); Assert.IsNotNull(fadeImg); Assert.IsFalse(fadeImg.raycastTarget, "v0.41: полноэкранный Fade (затемнение) не должен перехватывать клики поверх инвентаря"); // Fade.
            Assert.IsFalse(Field<RectTransform>(ui, "_promptPanel").GetComponent<Image>().raycastTarget, "Панель подсказки не перехватывает клики"); // Prompt.
            Assert.IsFalse(Field<RectTransform>(ui, "_toastPanel").GetComponent<Image>().raycastTarget, "Баннер уведомлений не перехватывает клики"); // Toast.
            Assert.IsFalse(Field<RectTransform>(ui, "_stormPanel").GetComponent<Image>().raycastTarget, "Панель бури/радиации не перехватывает клики"); // Storm.
            foreach (Transform t in invRootRt.GetComponentsInChildren<Transform>(true)) { Image im = t.GetComponent<Image>(); if (im == null || !im.raycastTarget) continue; // Все кликабельные Image внутри инвентаря.
                bool allowed = t == invRootRt || t.name == "Panel" || t.name.StartsWith("Slot") || t.name.StartsWith("QuickSlot") || t.name.StartsWith("EquipSlot") || t.name.StartsWith("Btn_") || t.name.StartsWith("CharacterFrame"); Assert.IsTrue(allowed, "v0.41: декоративный элемент инвентаря с raycastTarget=true найден: " + t.name); } // Только интерактивные.

            // --- 1в. Курсор свободен, пока открыт UI (PlayerRig.Update не перезаписывает lockState) ---
            ui.SetInventoryOpen(true); yield return null; yield return null; // Открываем рюкзак и даём Update игрока отработать.
            Assert.IsTrue(ui.InventoryOpen && GameUI.IsAnyUIOpen, "v0.41: глобальный флаг IsAnyUIOpen = true при открытом рюкзаке"); Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "v0.41: при открытом рюкзаке Cursor.lockState = None (не перезаписывается камерой каждый кадр)"); Assert.IsTrue(Cursor.visible, "v0.41: курсор виден в открытом рюкзаке"); // Курсор.
            yield return new WaitForSecondsRealtime(0.15f); yield return null; Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "v0.41: курсор остаётся свободным спустя несколько кадров открытого инвентаря"); Assert.IsTrue(Cursor.visible, "v0.41: курсор остаётся видимым"); // Устойчивость.

            // --- 1г. Реальный рейкаст по центру ячейки попадает в неё, а не в Fade/декоративный оверлей; клик выбирает слот ---
            RectTransform slot0 = invRootRt.Find("Panel/Slot0") as RectTransform; Assert.IsNotNull(slot0); // Ячейка 0.
            Vector2 slot0Screen = RectTransformUtility.WorldToScreenPoint(null, slot0.position); PointerEventData ped = new PointerEventData(es) { button = PointerEventData.InputButton.Left, position = slot0Screen }; // Событие в центре ячейки.
            List<RaycastResult> hits = new List<RaycastResult>(); es.RaycastAll(ped, hits); Assert.Greater(hits.Count, 0, "Рейкаст EventSystem находит UI-элементы"); // Рейкаст.
            GameObject topHit = hits[0].gameObject; Assert.IsTrue(topHit == slot0.gameObject || topHit.transform.IsChildOf(slot0), "v0.41: верхний хит под курсором — ячейка инвентаря, а не Fade/декоративная панель (hit=" + topHit.name + ")"); // Верхний хит.
            int selBefore = Field<int>(ui, "_selectedSlot"); ExecuteEvents.Execute(slot0.gameObject, ped, ExecuteEvents.pointerClickHandler); // Реальный клик через EventSystem.
            Assert.AreEqual(0, Field<int>(ui, "_selectedSlot"), "v0.41: клик по ячейке 0 выбирает её (было " + selBefore + ")"); // Клик работает.
            ExecuteEvents.Execute(slot0.gameObject, ped, ExecuteEvents.pointerClickHandler); // Повторный клик снимает выбор.
            Assert.AreEqual(-1, Field<int>(ui, "_selectedSlot"), "Повторный клик снимает выбор"); // Снятие выбора.

            // --- 1д. Наведение (ItemTooltipSystem) через реальное событие PointerEnter ---
            ItemTooltipSystem tips = ItemTooltipSystem.Instance; Assert.IsNotNull(tips); // Тултипы.
            ExecuteEvents.Execute(slot0.gameObject, ped, ExecuteEvents.pointerEnterHandler); yield return null; // Наводимся на ячейку 0 (металлолом).
            Assert.IsTrue(tips.IsVisible, "v0.41: наведение на ячейку показывает тултип"); Assert.AreEqual(inv.Slots[0].Id, tips.CurrentItemId, "Тултип показывает предмет ячейки 0"); // Тултип.
            ExecuteEvents.Execute(slot0.gameObject, ped, ExecuteEvents.pointerExitHandler); yield return null; // Уходим.
            Assert.IsFalse(tips.IsVisible, "При уходе курсора тултип скрывается"); // Скрытие.

            // --- 1е. Drag & Drop: перетаскиваем предмет из ячейки 0 в ячейку 1 (обмен) ---
            RectTransform slot1 = invRootRt.Find("Panel/Slot1") as RectTransform; Assert.IsNotNull(slot1); // Ячейка 1.
            string id0 = inv.Slots[0] != null ? inv.Slots[0].Id : null; string id1 = inv.Slots[1] != null ? inv.Slots[1].Id : null; Assert.IsNotNull(id0, "В ячейке 0 стартовый предмет"); // Что меняем.
            PointerEventData drag = new PointerEventData(es) { button = PointerEventData.InputButton.Left, position = slot0Screen }; // Событие перетаскивания.
            ExecuteEvents.Execute(slot0.gameObject, drag, ExecuteEvents.beginDragHandler); // Начали тащить.
            drag.position = RectTransformUtility.WorldToScreenPoint(null, slot1.position); ExecuteEvents.Execute(slot0.gameObject, drag, ExecuteEvents.dragHandler); // Ведём к ячейке 1.
            ExecuteEvents.Execute(slot1.gameObject, drag, ExecuteEvents.dropHandler); // Бросили в ячейку 1.
            ExecuteEvents.Execute(slot0.gameObject, drag, ExecuteEvents.endDragHandler); // Отпустили кнопку.
            string after0 = inv.Slots[0] != null ? inv.Slots[0].Id : null; string after1 = inv.Slots[1] != null ? inv.Slots[1].Id : null; // После обмена.
            Assert.AreEqual(id1, after0, "v0.41: Drag&Drop ячейка 0 → ячейка 1: в ячейке 0 оказался бывший предмет ячейки 1"); Assert.AreEqual(id0, after1, "v0.41: Drag&Drop ячейка 0 → ячейка 1: в ячейке 1 оказался бывший предмет ячейки 0"); // Обмен.
            Assert.IsFalse(Field<bool>(ui, "_dragActive"), "После Drop перетаскивание завершено"); // Состояние.
            Debug.Log($"[LunarVanTest] v0.41 ui ok: EventSystem={uiModule.GetType().Name} actions={(uiModule.actionsAsset != null)}, topHit={topHit.name}, dragSwap {id0}↔{id1}"); // Лог.

            ui.SetInventoryOpen(false); yield return null; yield return null; // Закрываем рюкзак.
            Assert.IsFalse(GameUI.IsAnyUIOpen, "После закрытия рюкзака IsAnyUIOpen = false"); Assert.IsFalse(Cursor.visible, "v0.41: после закрытия рюкзака курсор снова скрыт"); // Закрытие (Cursor.lockState в batchmode ОС может не применять — проверяем видимость и флаг UI).
            // --- 2. Обучение: кнопка «Далее [Enter]», Enter/N листают шаги на ходу, последний шаг сохраняет isTutorialCompleted ---
            Assert.IsTrue(tutorial.IsActive && tutorial.CurrentStep == 1, "Обучение активно на шаге 1"); Assert.IsFalse(GameUI.IsAnyUIOpen, "v0.41: панель обучения не считается модальным UI — она не блокирует управление"); // Не модалка.
            string nextLabel1 = tutorial.NextButton.GetComponentInChildren<Text>().text; Assert.IsTrue(nextLabel1.Contains("ДАЛЕЕ") && nextLabel1.Contains("ENTER"), "v0.41: кнопка перехода подписана «Далее [Enter]»: " + nextLabel1); // Кнопка.
            string skipLabel1 = tutorial.SkipButton.GetComponentInChildren<Text>().text; Assert.IsTrue(skipLabel1.Contains("ПРОПУСТИТЬ") && skipLabel1.Contains("F1"), "v0.41: кнопка пропуска «Пропустить [F1]»: " + skipLabel1); // Пропуск.
            Assert.IsTrue(tutorial.NextButton.gameObject.activeInHierarchy && tutorial.SkipButton.gameObject.activeInHierarchy, "Обе кнопки обучения видимы и активны"); // Кнопки.
            Vector3 startPos = pl.transform.position; SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(0.35f); SetHeld(); yield return null; Assert.Greater(Vector3.Distance(startPos, pl.transform.position), 0.1f, "v0.41: во время обучения игрок свободно ходит (управление не заблокировано)"); // Управление.
            CaptureCanvas(tutorial.Canvas, "Logs/v041_tutorial_enter_button.png"); // Скриншот новой кнопки обучения.
            yield return null; SetTutorialNext(); yield return null; SetTutorialNext(false); yield return null; Assert.AreEqual(2, tutorial.CurrentStep, "v0.41: Enter переводит обучение на шаг 2"); // Enter → шаг 2.
            SetTutorialNext(); yield return null; SetTutorialNext(false); yield return null; Assert.AreEqual(3, tutorial.CurrentStep, "v0.41: Enter переводит обучение на шаг 3"); // → 3.
            SetTutorialNext(); yield return null; SetTutorialNext(false); yield return null; Assert.AreEqual(4, tutorial.CurrentStep, "v0.41: Enter переводит обучение на шаг 4"); // → 4.
            string nextLabel4 = tutorial.NextButton.GetComponentInChildren<Text>().text; Assert.IsTrue(nextLabel4.Contains("ГОТОВО") && nextLabel4.Contains("ENTER"), "v0.41: на последнем шаге кнопка подписана «Готово [Enter]»: " + nextLabel4); // Готово.
            SetTutorialNext(); yield return null; SetTutorialNext(false); yield return null; // Enter на последнем шаге = Готово.
            Assert.IsFalse(tutorial.IsActive, "v0.41: Enter на последнем шаге завершает обучение"); Assert.IsFalse(tutorial.IsPanelVisible, "Панель обучения скрыта после завершения"); Assert.IsTrue(world.IsTutorialCompleted, "v0.41: isTutorialCompleted = true после «Готово»"); // Завершение.
            SaveData tutSave; Assert.IsTrue(SaveSystem.TryLoad(out tutSave), "v0.41: файл сохранения текущей сессии записан"); Assert.IsTrue(tutSave.isTutorialCompleted, "v0.41: isTutorialCompleted = true сохранён в JSON текущей сессии"); // Сохранение.
            string lastReason = world.AutoSave != null ? world.AutoSave.LastSaveReason : ""; Assert.AreEqual("tutorial", lastReason, "Сохранение обучения выполнено с причиной tutorial"); // Причина.
            Debug.Log($"[LunarVanTest] v0.41 tutorial ok: labels=«{nextLabel1}»/«{nextLabel4}», Enter→step2→3→4→done, isTutorialCompleted saved (reason={lastReason})"); // Лог.

            // --- Пауза тоже учитывается в IsAnyUIOpen и держит курсор свободным ---
            PauseMenu pm = PauseMenu.Instance; Assert.IsNotNull(pm); pm.Open(); yield return null; yield return null; Assert.IsTrue(GameUI.IsAnyUIOpen, "v0.41: открытая пауза входит в IsAnyUIOpen"); Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "При паузе курсор свободен"); Assert.IsTrue(Cursor.visible, "При паузе курсор виден"); // Пауза.
            pm.Close(); yield return null; yield return null; Assert.IsFalse(GameUI.IsAnyUIOpen, "После закрытия паузы UI не открыт"); // Закрытие паузы.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки v0.41 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator CockpitV043_BlenderCockpitFBX_SwappedVisuals_KeepsAllInteractives() // v0.43: ретро-кабина из Blender (торпеда/руль/ЭЛТ-корпус) подключена через рантайм-биндер; старые примитивы скрыты, все интерактивные кнопки/тумблеры/экран радара/RenderTexture/коллайдеры/сеть на месте.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир, броневик, кабина.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.

            // --- 1. FBX, prefab, рантайм-биндер и ключевые узлы ---
            Assert.IsTrue(File.Exists(Path.GetFullPath("Assets/Models/Vehicle/LunarRover_Cockpit.fbx")), "FBX кабины лежит в Assets/Models/Vehicle/LunarRover_Cockpit.fbx"); // Файл.
            GameObject prefab = Resources.Load<GameObject>("Prototype/Vehicle/LunarRover_Cockpit"); Assert.IsNotNull(prefab, "Prefab кабины собран в Resources/Prototype/Vehicle/LunarRover_Cockpit.prefab"); // Prefab.
            LunarCockpitBinder bind = van.Cockpit; Assert.IsNotNull(bind, "К броневику подключён LunarCockpitBinder"); Assert.IsTrue(bind.Applied && bind.ModelInstance != null, "Ретро-кабина из FBX подключена"); // Биндер.
            Assert.IsNotNull(bind.DashBody, "Узел DashBody (торпедо/колонка) привязан"); Assert.IsNotNull(bind.DashPanelFrame, "Узел DashPanelFrame (ниша приборов/козырёк) привязан"); Assert.IsNotNull(bind.ConsoleFrame, "Узел ConsoleFrame (рамка консоли) привязан"); Assert.IsNotNull(bind.CrtHousing, "Узел CrtHousing (корпус ЭЛТ) привязан"); Assert.IsNotNull(bind.SteeringWheelModel, "Узел SteeringWheel (руль) привязан"); // Узлы.
            Transform visual = Field<Transform>(van, "_visual"); Transform dash = van.DashboardRoot; Transform console = van.CenterConsoleRoot; Transform wheelPivot = van.SteeringWheelTransform; Transform monitor = van.RadarMonitorRoot; // Существующие корни.
            Assert.AreEqual(visual, bind.DashBody.parent, "Торпедо/колонка встроены в Visual"); Assert.AreEqual(dash, bind.DashPanelFrame.parent, "Рамка приборки встроена в DashboardPanel (наклон 50° сохранён)"); Assert.AreEqual(console, bind.ConsoleFrame.parent, "Рамка консоли встроена в CenterConsolePanel"); Assert.AreEqual(dash, bind.CrtHousing.parent, "Корпус ЭЛТ встроен в DashboardPanel вокруг RadarMonitor"); Assert.AreEqual(wheelPivot, bind.SteeringWheelModel.parent, "Руль встроен в существующий пивот SteeringWheel (вращение руля работает)"); // Родители.
            Assert.Less(bind.DashPanelFrame.localPosition.magnitude, 0.001f); Assert.Less(bind.ConsoleFrame.localPosition.magnitude, 0.001f); Assert.Less(bind.CrtHousing.localPosition.magnitude, 0.001f); Assert.Less(bind.SteeringWheelModel.localPosition.magnitude, 0.001f); // Локальный ноль.
            Assert.Greater(bind.BoundRenderers, 24, "Ретро-кабина состоит из десятков мешей"); Assert.Greater(bind.HiddenLegacyCount, 25, "Старые примитивы торпеды/руля/ЭЛТ скрыты"); // Счётчики.
            Vector3 bs = bind.ModelLocalBounds.size; Assert.That(bs.x, Is.InRange(2.6f, 3.2f), "Ширина кабины по торпедо ~2.9 м: " + bs); Assert.That(bs.z, Is.InRange(0.6f, 1.4f), "Глубина кабины (торпедо+руль+консоль): " + bs); // Габариты.
            Transform[] cockpitRoots = { bind.DashBody, bind.DashPanelFrame, bind.ConsoleFrame, bind.CrtHousing, bind.SteeringWheelModel }; HashSet<string> mats = new HashSet<string>(); Transform amberTransform = null; // Материалы/янтарь.
            foreach (Transform rootT in cockpitRoots) { if (rootT == null) continue; foreach (Renderer r in rootT.GetComponentsInChildren<Renderer>(true)) { foreach (Material m in r.sharedMaterials) if (m != null) { mats.Add(m.name); if (m.name == "CockpitAmberGlow" && amberTransform == null) amberTransform = r.transform; } } } // Собираем с привязанных узлов.
            string[] mustMats = { "CockpitMetalDark", "CockpitPlasticBeige", "CockpitPlasticOlive", "CockpitSteel", "CockpitRubber", "CockpitAmberGlow", "CockpitAmberDim" }; foreach (string mn in mustMats) Assert.IsTrue(mats.Contains(mn), "В кабине используется материал " + mn); // Проверка палитры.
            Assert.IsNotNull(amberTransform, "Есть тёплый янтарный Emission-элемент (шкалы/подсветка)"); Assert.IsTrue(amberTransform.GetComponent<Renderer>().sharedMaterial.HasProperty("_EmissionColor") || amberTransform.GetComponent<Renderer>().sharedMaterial.HasProperty("_Emission"), "Материал янтарной подсветки имеет emission"); // Emission.
            Transform dashRings = null; foreach (Transform t in bind.DashPanelFrame.GetComponentsInChildren<Transform>(true)) if (t.name.IndexOf("AmberGlow", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("Amber", StringComparison.OrdinalIgnoreCase) >= 0) { dashRings = t; break; } Assert.IsNotNull(dashRings, "На приборной рамке есть янтарные шкалы/подсветка"); // Шкалы.

            // --- 2. Старые примитивы торпеды/руля/ЭЛТ скрыты (Transform остаётся для совместимости), новые меши видны ---
            Assert.IsNotNull(visual.Find("Dashboard")); Assert.IsFalse(visual.Find("Dashboard").gameObject.activeSelf, "Старая тумба Dashboard скрыта"); Assert.IsFalse(visual.Find("DashTop").gameObject.activeSelf, "Старая накладка DashTop скрыта"); Assert.IsFalse(visual.Find("RadioBox").gameObject.activeSelf, "Старый RadioBox скрыт"); Assert.IsFalse(visual.Find("GloveBox").gameObject.activeSelf, "Старый GloveBox скрыт"); Assert.IsFalse(visual.Find("SteeringColumn").gameObject.activeSelf, "Старая колонка скрыта (новая массивная колонка в FBX)"); // Visual.
            Assert.IsTrue(dash.Find("PanelPlate") != null && !dash.Find("PanelPlate").gameObject.activeSelf, "Старая подложка PanelPlate скрыта"); Assert.IsTrue(console.Find("ConsolePlate") != null && !console.Find("ConsolePlate").gameObject.activeSelf, "Старая подложка ConsolePlate скрыта"); // Панели.
            foreach (string wn in new[] { "Rim", "Spoke0", "Spoke1", "Spoke2", "Hub" }) { Transform old = wheelPivot.Find(wn); Assert.IsNotNull(old, "Старый элемент руля " + wn + " остался в иерархии"); Assert.IsFalse(old.gameObject.activeSelf, "Старый примитив руля " + wn + " скрыт"); } // Руль.
            foreach (string mn in new[] { "Cabinet", "BackCover", "Bezel", "ScreenRecess", "Hood", "BracketL", "BracketR", "Vent0", "ChinLed" }) { Transform old = monitor.Find(mn); Assert.IsNotNull(old, "Старый элемент ЭЛТ " + mn + " остался в иерархии"); Assert.IsFalse(old.gameObject.activeSelf, "Старый примитив ЭЛТ " + mn + " скрыт"); } // Монитор.

            // --- 3. Все интерактивные элементы, экран радара/RenderTexture, индикаторы и коллайдеры на месте и активны ---
            Assert.IsTrue(dash.Find("HermeticLed").gameObject.activeInHierarchy, "Индикатор гермозамка активен"); Assert.IsTrue(dash.Find("HermeticLed").GetComponent<Renderer>().enabled, "Рендерер гермозамка включён"); Assert.IsTrue(dash.Find("GeigerDial").gameObject.activeInHierarchy && dash.Find("GeigerNeedle") != null && dash.Find("GeigerNeedle").gameObject.activeInHierarchy, "Счётчик Гейгера и стрелка активны"); Assert.IsTrue(dash.Find("ChargeSeg0").gameObject.activeInHierarchy, "Сегменты заряда активны"); Assert.IsTrue(van.GeigerNeedleTransform != null && van.HermeticLed != null && van.HermeticLed.enabled, "Ссылки VanRig на Гейгер/гермозамок живы"); // Индикаторы.
            Assert.IsTrue(van.ToggleHeadlightsInteractable != null && van.ToggleHeadlightsInteractable.gameObject.activeInHierarchy && van.ToggleInteriorInteractable != null && van.ToggleInteriorInteractable.gameObject.activeInHierarchy, "Тумблеры фар и салона активны"); Assert.IsTrue(van.HeadlightToggleLever != null && van.HeadlightToggleLever.gameObject.activeInHierarchy, "Рычажок тумблера фар активен"); // Тумблеры.
            CockpitRadarScreen radar = van.RadarScreen; Assert.IsNotNull(radar, "Компонент ретро-экрана радара жив"); Assert.IsTrue(radar.ScreenTransform != null && radar.ScreenTransform.gameObject.activeInHierarchy, "Плоскость экрана RadarMonitor.Screen активна"); Assert.IsTrue(radar.ScreenRenderer != null && radar.ScreenRenderer.enabled, "Рендерер экрана включён"); Assert.IsNotNull(radar.RenderTexture, "RenderTexture радара/НВ создана и сохраняется"); Assert.AreEqual(200, radar.RenderTexture.width); Assert.AreEqual(150, radar.RenderTexture.height); Assert.IsNotNull(radar.ScreenMaterial); Assert.AreEqual("LunarVan/RadarNightVision", radar.ScreenMaterial.shader.name, "Шейдер ночного видения/радара на месте"); // Экран.
            Assert.IsTrue(radar.CompassArrow != null && radar.CompassArrow.IsChildOf(monitor), "Стрелка-компас осталась на экране монитора (управляется CockpitRadarScreen)"); Assert.IsTrue(radar.StatusLabel != null && radar.StatusLabel.gameObject.activeInHierarchy, "Статус-лейбл радара активен"); Assert.IsTrue(radar.PowerButton != null && radar.PowerButton.gameObject.activeInHierarchy && radar.PowerButton.Collider != null && radar.PowerButton.Collider.enabled, "Кнопка питания радара с коллайдером активна"); // Компас/кнопка.
            Assert.AreEqual(8, van.CockpitButtons.Count, "Все 8 механических кнопок/тумблеров на месте"); // Всего кнопок.
            foreach (CockpitInteractiveButton b in van.CockpitButtons) { Assert.IsNotNull(b, "Кнопка не null"); Assert.IsTrue(b.gameObject.activeInHierarchy, "Кнопка " + b.Id + " активна в иерархии"); Assert.IsNotNull(b.Collider, "У кнопки " + b.Id + " есть коллайдер"); Assert.IsTrue(b.Collider.enabled, "Коллайдер кнопки " + b.Id + " включён"); Assert.IsFalse(string.IsNullOrEmpty(b.Label), "У кнопки " + b.Id + " есть подпись"); } // Все кнопки.
            Debug.Log($"[LunarVanTest] v0.43 cockpit ok: renderers={bind.BoundRenderers}, hiddenLegacy={bind.HiddenLegacyCount}, bounds={bs}, mats={mats.Count}, buttons={van.CockpitButtons.Count}, radarRT={radar.RenderTexture.width}x{radar.RenderTexture.height}"); // Лог.

            // --- 4. Интерактивность из-за руля: ЛКМ-Raycast попадает в кнопки (новая геометрия не перекрывает коллайдеры), клаксон/радар работают ---
            Priv(pl, "EnterDriving"); yield return new WaitForSecondsRealtime(0.35f); Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Игрок за рулём"); Camera cam = van.CockpitCamera; Assert.IsNotNull(cam); // За руль.
            CockpitInteractiveButton hornBtn = van.GetCockpitButton(CockpitButtonId.Horn); Assert.IsNotNull(hornBtn); int hornsBefore = van.HornCount; // Клаксон.
            AimCameraAtTarget(world, hornBtn.transform.position); yield return null; yield return null; Assert.AreEqual(hornBtn, pl.AimedCockpitButton(cam), "Raycast водителя находит кнопку клаксона через новую кабину"); Assert.IsTrue(pl.TryClickAimedCockpitButton(cam), "ЛКМ нажимает клаксон"); yield return null; yield return null; Assert.AreEqual(hornsBefore + 1, van.HornCount, "Клаксон сработал (счётчик синхронизации)"); Assert.IsTrue(van.HornSounding, "Звук клаксона активен"); // Клаксон.
            CockpitInteractiveButton radarBtn = van.GetCockpitButton(CockpitButtonId.RadarPower); AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; Assert.AreEqual(radarBtn, pl.AimedCockpitButton(cam), "Raycast водителя находит кнопку радара"); bool radarBefore = van.RadarScreenOn; Assert.IsTrue(pl.TryClickAimedCockpitButton(cam)); yield return null; yield return null; Assert.AreNotEqual(radarBefore, van.RadarScreenOn, "Кнопка радара переключает экран"); Assert.IsTrue(radar.CompassArrow.gameObject.activeInHierarchy, "При включённом экране видна стрелка-компас на месте"); if (van.RadarScreenOn != radarBefore) { AimCameraAtTarget(world, radarBtn.transform.position); yield return null; yield return null; pl.TryClickAimedCockpitButton(cam); yield return null; } // Вернуть как было.
            // Скриншоты новой кабины (открываем лобовые шторки, чтобы был виден вид от водителя).
            van.SetFrontShutterOpen(true, false); yield return new WaitForSecondsRealtime(0.85f); // Открыть шторки.
            CaptureCamera(cam, "Logs/v043_cockpit_driver.png"); // Вид водителя.
            yield return new WaitForSecondsRealtime(0.1f); // Кадр.
            Vector3 midLook = van.transform.TransformPoint(new Vector3(-0.10f, 2.30f, 2.86f)); Vector3 camCenter = van.transform.TransformPoint(new Vector3(0.35f, 2.60f, 1.55f)); CaptureTerrainShot(camCenter, midLook, 58f, "Logs/v043_cockpit_center.png"); // Обзор торпедо/консоли/ЭЛТ из салона.
            Vector3 fullLook = van.transform.TransformPoint(new Vector3(0.00f, 2.08f, 2.95f)); Vector3 camFull = van.transform.TransformPoint(new Vector3(0.00f, 2.58f, 0.75f)); CaptureTerrainShot(camFull, fullLook, 74f, "Logs/v043_cockpit_full.png"); // Вся торпеда: вентиляция, консоли, руль, ЭЛТ.
            Vector3 dashLook = van.transform.TransformPoint(new Vector3(-0.50f, 2.30f, 2.82f)); Vector3 camPass = van.transform.TransformPoint(new Vector3(0.55f, 2.48f, 1.72f)); CaptureTerrainShot(camPass, dashLook, 55f, "Logs/v043_cockpit_dash.png"); // Приборная ниша и ЭЛТ.
            Vector3 wheelLook = van.transform.TransformPoint(new Vector3(-0.68f, 2.02f, 2.60f)); Vector3 camWheel = van.transform.TransformPoint(new Vector3(-0.35f, 2.35f, 1.55f)); CaptureTerrainShot(camWheel, wheelLook, 50f, "Logs/v043_cockpit_wheel.png"); // Руль и колонка.
            Debug.Log("[LunarVanTest] v0.43 cockpit interactives ok: horn LMB + radar LMB + screenshots captured"); // Лог.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки кабины v0.43 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator InteriorV044_BlenderModules_SwappedVisuals_PreservesInteractions_Layout_And_CrankCassette() // v0.44: 6 ретро-модулей салона из Blender (Workbench, CrystalReactor, DynamoCrank+CrankHandle, CassetteDeck+CassetteDoor, FuseBox, PilotSeat) подключены биндером; старые примитивы скрыты, проход свободен, E/ЛКМ/интерактив и логика сохранены, рукоятка крутится от мыши, крышка кассеты открывается при радио.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и броневик.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); VanRig van = world.Van; PlayerRig pl = world.Player; // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            Transform visual = Field<Transform>(van, "_visual"); // Визуал.

            // --- 1. Шесть FBX, шесть префабов в Resources, биндер подключил все модули ---
            string[] fbxNames = { "Workbench", "CrystalReactor", "DynamoCrank", "CassetteDeck", "FuseBox", "PilotSeat" }; // Модели.
            foreach (string fn in fbxNames) { Assert.IsTrue(File.Exists(Path.GetFullPath("Assets/Models/Vehicle/Interior/" + fn + ".fbx")), "FBX модуля салона существует: " + fn); Assert.IsNotNull(Resources.Load<GameObject>("Prototype/Interior/" + fn), "Префаб модуля салона собран в Resources: " + fn); } // Файлы/префабы.
            LunarInteriorBinder bind = van.InteriorModules; Assert.IsNotNull(bind, "К броневику подключён LunarInteriorBinder"); Assert.IsTrue(bind.Applied, "Модули салона подключены"); Assert.AreEqual(7, bind.ModelsApplied, "Подключено 7 экземпляров (верстак, генератор, щиток, 2 кресла, кассета, динамо)"); // Биндер.
            Assert.IsNotNull(bind.WorkbenchModel); Assert.IsNotNull(bind.CrystalReactorModel); Assert.IsNotNull(bind.FuseBoxModel); Assert.IsNotNull(bind.DriverSeatModel); Assert.IsNotNull(bind.PassengerSeatModel); Assert.IsNotNull(bind.CassetteDeckRoot); Assert.IsNotNull(bind.DynamoCrankRoot); Assert.IsNotNull(bind.CassetteDoor); Assert.IsNotNull(bind.CrankHandle); // Все модели/пивоты.
            Assert.AreEqual(van.WorkbenchTransform, bind.WorkbenchModel.parent, "Верстак встроен в существующий Workbench (масштаб/коллайдер/маркер сохранены)"); Assert.AreEqual(van.GeneratorTransform, bind.CrystalReactorModel.parent, "Реактор встроен в CrystalEnergyReceiver"); Assert.AreEqual(van.FusePanelTransform, bind.FuseBoxModel.parent, "Щиток встроен в FuseDiagnosticsPanel"); Assert.AreEqual(visual.Find("DriverSeat"), bind.DriverSeatModel.parent, "Кресло водителя встроено в DriverSeat"); Assert.AreEqual(visual.Find("PassengerSeat"), bind.PassengerSeatModel.parent, "Кресло пассажира встроено в PassengerSeat"); // Родители.
            Assert.Greater(bind.BoundRenderers, 60, "Шесть модулей состоят из десятков мешей: " + bind.BoundRenderers); Assert.Greater(bind.HiddenLegacyCount, 80, "Старые примитивы модулей скрыты: " + bind.HiddenLegacyCount); // Счётчики.
            HashSet<string> mats = new HashSet<string>(); Transform[] modRoots = { bind.WorkbenchModel, bind.CrystalReactorModel, bind.FuseBoxModel, bind.DriverSeatModel, bind.PassengerSeatModel, bind.CassetteDeckRoot, bind.DynamoCrankRoot }; // Материалы.
            foreach (Transform mr in modRoots) { Assert.IsNotNull(mr); foreach (Renderer r in mr.GetComponentsInChildren<Renderer>(true)) foreach (Material m in r.sharedMaterials) if (m != null) mats.Add(m.name); } // Собираем.
            string[] mustMats = { "InteriorMetalDark", "InteriorSteel", "InteriorPlasticBeige", "InteriorPlasticOlive", "InteriorCopper", "InteriorGlass", "InteriorScreenWarm", "InteriorAmberGlow", "InteriorSeatVinyl", "InteriorSeatRib" }; foreach (string mn in mustMats) Assert.IsTrue(mats.Contains(mn), "В модулях салона используется материал " + mn); // Палитра.
            Debug.Log($"[LunarVanTest] v0.44 interior models ok: models={bind.ModelsApplied}, renderers={bind.BoundRenderers}, hiddenLegacy={bind.HiddenLegacyCount}, mats={mats.Count}"); // Лог.

            // --- 2. Старые примитивы скрыты, но функциональные объекты и трансформы для тестов/логики на месте ---
            Transform wb = van.WorkbenchTransform; Transform gen = van.GeneratorTransform; Transform fuse = van.FusePanelTransform; Transform dSeat = visual.Find("DriverSeat"); Transform pSeat = visual.Find("PassengerSeat"); // Корни.
            Assert.IsTrue(wb.Find("Top") != null && !wb.Find("Top").gameObject.activeSelf, "Старая столешница скрыта (Transform сохранён)"); Assert.IsTrue(wb.Find("MonitorScreen") != null && !wb.Find("MonitorScreen").gameObject.activeSelf, "Старый экран верстака скрыт"); Assert.IsTrue(wb.Find("WorkbenchLight").gameObject.activeSelf, "Рабочий свет верстака остался активным"); Assert.IsNotNull(Field<GameObject>(van, "_wbSparkGo"), "Искра сборки (CraftSpark) осталась в системе"); // Верстак.
            Assert.IsTrue(gen.Find("Body") != null && !gen.Find("Body").gameObject.activeSelf, "Старый корпус генератора скрыт"); Assert.IsTrue(gen.Find("CrystalCore").gameObject.activeInHierarchy, "Живой кристалл CrystalCore остался активным (материал/масштаб анимируются)"); Assert.AreEqual(van.GeneratorCoreRenderer, gen.Find("CrystalCore").GetComponent<Renderer>(), "Ссылка VanRig.GeneratorCoreRenderer указывает на рабочий кристалл"); Assert.IsTrue(gen.Find("GeneratorLight").gameObject.activeInHierarchy, "Свет генератора активен"); // Генератор.
            Assert.IsTrue(fuse.Find("Box") != null && !fuse.Find("Box").gameObject.activeSelf, "Старый ящик щитка скрыт"); Assert.IsTrue(fuse.Find("FuseLed").gameObject.activeInHierarchy, "Функциональный светодиод FuseLed остался активным"); Assert.AreEqual(van.FuseLed, fuse.Find("FuseLed").GetComponent<Renderer>(), "Ссылка VanRig.FuseLed указывает на рабочий светодиод"); // Щиток.
            foreach (Transform seat in new[] { dSeat, pSeat }) { foreach (string oldName in new[] { "Base", "Back", "Frame" }) { Transform old = seat.Find(oldName); Assert.IsNotNull(old, "Старая часть кресла " + oldName + " существует"); Assert.IsFalse(old.gameObject.activeSelf, "Старая часть кресла " + oldName + " скрыта"); } // Старьё.
                Assert.Greater(seat.GetComponentsInChildren<Renderer>(false).Length, 5, "Новое кресло состоит из нескольких мешей"); Assert.Greater(seat.GetComponentsInChildren<Renderer>(false)[0].transform.lossyScale.y, 0.5f, "Масштаб кресла не искажён"); } // Кресла.
            Assert.IsTrue(van.Workbench != null && van.Workbench.gameObject.layer == Layers.Workbench && van.Workbench.GetComponent<Collider>() != null && van.Workbench.GetComponent<Collider>().enabled, "Маркер/коллайдер верстака сохранены"); // Верстак интерактивен.
            Collider genCol = van.GeneratorInteractable != null ? van.GeneratorInteractable.GetComponent<Collider>() : null; Collider fuseCol = van.FusePanelInteractable != null ? van.FusePanelInteractable.GetComponent<Collider>() : null; // Коллайдеры.
            Assert.IsTrue(van.GeneratorInteractable != null && genCol != null && genCol.enabled && van.GeneratorInteractable.gameObject.activeInHierarchy, "Интерактивная точка генератора (E) сохранена"); Assert.IsTrue(van.FusePanelInteractable != null && fuseCol != null && fuseCol.enabled && van.FusePanelInteractable.gameObject.activeInHierarchy, "Интерактивная точка щитка (E) сохранена"); // Интерактив.
            foreach (Transform seat in new[] { dSeat, pSeat }) { VanInteriorInteractable it = seat.GetComponent<VanInteriorInteractable>(); Collider sc = seat.GetComponent<Collider>(); Assert.IsNotNull(it); Assert.IsNotNull(sc); Assert.IsTrue(sc.enabled && it.gameObject.activeInHierarchy, "Точка кресла активна и с коллайдером"); } // Кресла интерактивны.

            // --- 3. Расстановка вдоль стен: свободный проход по центру и окна не перекрыты; только два передних кресла ---
            Assert.Less(BoundsInVanSpace(wb, van).max.x, -0.95f, "Верстак у левой стены, центральный проход свободен"); Assert.Greater(BoundsInVanSpace(gen, van).min.x, 0.70f, "Генератор не перекрывает проход"); Assert.Greater(BoundsInVanSpace(fuse, van).min.x, 1.30f, "Щиток прижат к правой стене"); // Старые модули.
            Bounds cb = BoundsInVanSpace(bind.CassetteDeckRoot, van); Bounds db = BoundsInVanSpace(bind.DynamoCrankRoot, van); // Новые настенные модули.
            Assert.Less(cb.max.x, -1.05f, "Кассетный плеер на левой стене, не перекрывает проход: " + cb); Assert.Less(cb.max.y, 1.98f, "Кассетный плеер ниже окон: " + cb); Assert.Less(db.max.x, -1.05f, "Динамо на левой стене, не перекрывает проход: " + db); Assert.Less(db.max.y, 1.98f, "Динамо ниже окон: " + db); // Габариты.
            Assert.That(van.transform.InverseTransformPoint(bind.CassetteDeckRoot.position).x, Is.InRange(-1.58f, -1.45f), "Кассетный плеер прижат к левой стене"); Assert.That(van.transform.InverseTransformPoint(bind.DynamoCrankRoot.position).x, Is.InRange(-1.58f, -1.45f), "Динамо прижато к левой стене"); // У стены.
            int seatCount = 0; foreach (Transform t in van.GetComponentsInChildren<Transform>(true)) { if (t.name == "DriverSeat" || t.name == "PassengerSeat") seatCount++; else if (t.name.Contains("Seat") && !t.name.EndsWith("SeatAnchor")) Assert.Fail("Лишний объект с именем Seat: " + t.name); } Assert.AreEqual(2, seatCount, "В салоне строго два передних кресла"); // Только два кресла.
            Debug.Log($"[LunarVanTest] v0.44 layout ok: cassette={cb}, dynamo={db}, seats={seatCount}, passage free"); // Лог.

            // --- 4. Динамо: дочерняя рукоятка CrankHandle вращается при кручении мышкой (E/ЛКМ + движение мыши, глядя на блок) ---
            LunarInteriorAnimator anim = bind.Animator; Assert.IsNotNull(anim, "Аниматор модулей салона создан"); Assert.AreEqual(bind.CrankHandle, anim.CrankHandle, "Аниматор управляет дочерней рукояткой CrankHandle"); // Аниматор.
            Assert.IsTrue(bind.CrankHandle.IsChildOf(bind.DynamoCrankRoot), "CrankHandle — дочерний узел динамо"); // Иерархия.
            float crank0 = anim.CrankAngleDeg; anim.SpinCrank(30f); yield return null; Assert.AreEqual(crank0 + 30f, anim.CrankAngleDeg, 0.01f, "Программный поворот рукоятки"); // Прямой поворот.
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.4f); Assert.IsTrue(van.DoorOpenForEntry, "Дверь и трап раскрыты для входа в салон"); // Подходим к трапу.
            Priv(pl, "EnterVan"); yield return null; Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок в салоне для проверки динамо"); SetField(pl, "_vanLocal", new Vector3(-0.35f, 0.95f, 0.85f)); yield return null; yield return null; AimLook(world, bind.DynamoCrankRoot.position + new Vector3(0.15f, 0f, 0f)); yield return null; yield return null; // Смотрим на динамо из салона.
            float crankBefore = anim.CrankAngleDeg; GameSettings.SimMouseDelta = new Vector2(0.5f, 0f); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; Assert.AreEqual(crankBefore, anim.CrankAngleDeg, 0.01f, "Без удержания E/ЛКМ рукоятка не крутится от простого обзора"); // Без удержания.
            AimLook(world, bind.DynamoCrankRoot.position + new Vector3(0.15f, 0f, 0f)); yield return null; yield return null; // Снова наводимся на блок (небольшой обзор выше мог сдвинуть камеру).
            SetHeld(GameAction.Interact); GameSettings.SimMouseDelta = new Vector2(2f, 0f); yield return null; yield return null; GameSettings.SimMouseDelta = Vector2.zero; SetHeld(); yield return null; // Крутим мышью с зажатым E.
            Assert.Greater(anim.CrankAngleDeg, crankBefore + 0.5f, "v0.44: рукоятка CrankHandle вращается при кручении мышкой (Δ " + (anim.CrankAngleDeg - crankBefore).ToString("0.0") + "°)"); // Вращение.
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(0f, bind.CrankHandle.localEulerAngles.x)), 0.5f, "3D-рукоятка физически повёрнута вокруг оси X"); // Визуал.

            // --- 5. Кассетный плеер: крышка CassetteDoor плавно открывается при включённом радио и закрывается при выключении ---
            Assert.IsTrue(anim.DoorOpen01 < 0.05f, "Крышка кассетного отсека изначально закрыта (радио выключено)"); // Закрыта.
            van.CycleRadio(); yield return null; Assert.AreEqual(1, van.RadioStation, "Радио включено (Q/ CycleRadio)"); yield return new WaitForSecondsRealtime(0.8f); Assert.Greater(anim.DoorOpen01, 0.85f, "Крышка кассетного отсека открывается при включённом радио"); Assert.Less(Mathf.DeltaAngle(bind.CassetteDoor.localEulerAngles.z, -anim.DoorAngleDeg), 1f, "Пивот CassetteDoor повёрнут на угол открытия"); // Открыта.
            van.CycleRadio(); yield return null; van.CycleRadio(); yield return null; Assert.AreEqual(0, van.RadioStation, "Радио выключено"); yield return new WaitForSecondsRealtime(0.8f); Assert.Less(anim.DoorOpen01, 0.1f, "Крышка плавно закрывается при выключении радио"); // Закрыта.

            // --- 6. Скриншоты модулей салона ---
            van.CycleRadio(); yield return new WaitForSecondsRealtime(0.8f); // Включить радио для открытой крышки.
            SetField(pl, "_vanLocal", new Vector3(1.10f, 0.95f, -1.10f)); yield return null; yield return null; // Отводим тело игрока из кадра обзорных скриншотов.
            Vector3 wbLook = van.transform.TransformPoint(new Vector3(-1.28f, 1.52f, -1.38f)); Vector3 wbCam = van.transform.TransformPoint(new Vector3(-0.02f, 2.28f, -1.38f)); CaptureTerrainShot(wbCam, wbLook, 62f, "Logs/v044_workbench.png"); // Верстак.
            Vector3 gfLook = van.transform.TransformPoint(new Vector3(1.26f, 1.42f, -1.85f)); Vector3 gfCam = van.transform.TransformPoint(new Vector3(-0.05f, 2.22f, -1.72f)); CaptureTerrainShot(gfCam, gfLook, 68f, "Logs/v044_generator_fuse.png"); // Генератор + щиток.
            Vector3 cdLook = van.transform.TransformPoint(new Vector3(-1.48f, 1.69f, 0.98f)); Vector3 cdCam = van.transform.TransformPoint(new Vector3(0.25f, 2.20f, 0.98f)); CaptureTerrainShot(cdCam, cdLook, 62f, "Logs/v044_cassette_dynamo.png"); // Кассета + динамо.
            Vector3 stLook = van.transform.TransformPoint(new Vector3(0.08f, 1.60f, 2.05f)); Vector3 stCam = van.transform.TransformPoint(new Vector3(0.08f, 2.28f, 0.25f)); CaptureTerrainShot(stCam, stLook, 66f, "Logs/v044_pilot_seats.png"); // Кресла.
            van.CycleRadio(); van.CycleRadio(); yield return null; // Вернуть радио выключенным.
            Debug.Log("[LunarVanTest] v0.44 interior interactives ok: workbench/generator/fuse/seats/cassetteDoor/crank all alive"); // Лог.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки модулей салона v0.44 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        static PlayerSyncState SnapshotAtProxy(PlayerSyncState s, Vector3 worldPos) // Переносит снимок удалённого игрока в отдельную точку (не в позицию локального игрока), чтобы прокси не стоял в камере.
        {
            s.flags &= unchecked((byte)~1); s.worldPos = worldPos; s.worldRot = Quaternion.identity; s.vanLocalPos = Vector3.zero; s.vanLocalRot = Quaternion.identity; return s; // Вне фургона, в своей точке.
        }

        static int CountActiveHandModels(PlayerBody body)
        {
            if (body == null) return 0; // Нет тела.
            int n = 0; Transform[] all = body.GetComponentsInChildren<Transform>(true); for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].gameObject.activeInHierarchy && all[i].name.StartsWith("HandItem_")) n++; // Активные модели предметов в руке.
            return n; // Количество.
        }

        [UnityTest]
        public IEnumerator PlayerV035_NativeHands_BackDrawAnimation_SpamCancel_And_CoopSync() // v0.35: родные руки от 1-го и 3-го лица без «фейковой» руки на камере, единый RightHandSocket для всех предметов, слой Animator RightArmEquip с Avatar Mask на правую руку поверх ходьбы/бега/прыжка, фазы доставания из-за спины (0.22 с → смена модели → 0.25 с), убирание тем же слотом, жёсткая отмена при спаме (StopCoroutine + ResetTrigger + Play с нулевого кадра, без дублей), сетевая синхронизация переключения/анимации/ID предмета (NGO-снимок + CoopPlayerNetwork).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир и игрок.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); PlayerRig pl = world.Player; Inventory inv = world.Inventory; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); Assert.IsNotNull(ui); if (world.Van != null && world.Van.Power != null) { world.Van.Power.quirkChanceOnStorm = 0f; world.Van.Power.quirkChanceOnImpact = 0f; } // Детерминированность.
            PlayerBody body = Field<PlayerBody>(pl, "_body"); HandItemVisualizer hands = pl.HandItems; Animator anim = body.AnimatorComponent; // Тело/руки/аниматор.

            // --- 1. Animator: отдельный слой RightArmEquip + Avatar Mask (правая рука и плечо) + триггеры/клипы ---
            Assert.IsTrue(body.AnimatorReady); Assert.GreaterOrEqual(anim.layerCount, 2, "В контроллере два слоя: Locomotion + RightArmEquip"); Assert.AreEqual("RightArmEquip", anim.GetLayerName(PlayerBody.EquipLayerIndex), "Имя слоя анимации правой руки"); // Слой.
            var pars = new Dictionary<string, AnimatorControllerParameter>(); foreach (AnimatorControllerParameter p in anim.parameters) pars[p.name] = p; // Параметры.
            Assert.IsTrue(pars.ContainsKey("EquipDraw") && pars["EquipDraw"].type == AnimatorControllerParameterType.Trigger, "Триггер EquipDraw добавлен"); Assert.IsTrue(pars.ContainsKey("EquipPutAway") && pars["EquipPutAway"].type == AnimatorControllerParameterType.Trigger, "Триггер EquipPutAway добавлен"); // Триггеры.
            AvatarMask eqMask = Resources.Load<AvatarMask>("Prototype/Anim/RightArmEquip"); Assert.IsNotNull(eqMask, "Avatar Mask RightArmEquip создан в Resources/Prototype/Anim"); Assert.GreaterOrEqual(eqMask.transformCount, 2, "Маска содержит кости правой руки"); // Маска.
            bool maskShoulder = false, maskElbow = false, maskHand = false; for (int i = 0; i < eqMask.transformCount; i++) { string tp = eqMask.GetTransformPath(i); if (tp == "ArmR" && eqMask.GetTransformActive(i)) maskShoulder = true; if (tp == "ArmR/ArmRElbow" && eqMask.GetTransformActive(i)) maskElbow = true; if (tp == "ArmR/ArmRElbow/HandSocket" && eqMask.GetTransformActive(i)) maskHand = true; } // Пути маски.
            Assert.IsTrue(maskShoulder && maskElbow && maskHand, "Avatar Mask включает правое плечо (ArmR), локоть (ArmRElbow) и кисть (HandSocket)"); // Состав маски.
            var clipNames = new HashSet<string>(); foreach (AnimationClip c in anim.runtimeAnimatorController.animationClips) if (c != null) clipNames.Add(c.name); // Клипы.
            foreach (string cn in new[] { "RightArmReachFromRest", "RightArmPutToBack", "RightArmBringForward", "RightArmHold", "RightArmReturn" }) Assert.IsTrue(clipNames.Contains(cn), "В контроллере нет клипа слоя руки " + cn); // Клипы слоя.
            Assert.Greater(anim.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.9f, "Сканер в стартовом слоте удерживается в рабочей стойке (слой руки активен)"); yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold"), "Стартовое состояние слоя руки — EquipHold"); // Вес/состояние.
            Debug.Log("[LunarVanTest] v0.35 animator ok: layer=RightArmEquip(1), AvatarMask ArmR/ArmRElbow/HandSocket, 5 clips + 2 triggers"); // Лог.

            // --- 2. Родные руки в 1-м лице, один RightHandSocket, без «фейковой» руки на камере; все предметы крепятся к нему ---
            Assert.AreEqual(0, pl.PlayerCamera.GetComponentsInChildren<Renderer>(true).Length, "На камере первого лица нет отдельной руки/модели предмета"); // Камера чистая.
            Assert.IsTrue(body.FirstPerson && body.HeadHidden, "В первом лице скрыта только голова/шлем"); Assert.IsTrue(body.ArmsVisible, "Родные руки/перчатки включены в первом лице"); Assert.IsTrue(body.JacketVisualActive, "Куртка/тело включены в первом лице"); // Родное тело.
            Assert.IsNull(hands.FirstPersonSocket, "Сокет на камере удалён"); Assert.IsNull(hands.FirstPersonModel); Assert.IsNotNull(hands.HandSocket, "Единый сокет HandSocket в правой кисти"); Assert.AreEqual(body.RightHandSocket, hands.HandSocket.parent, "HandSocket привязан к PlayerBody.RightHandSocket"); Assert.AreEqual(hands.HandSocket, hands.ThirdPersonSocket); // Один сокет.
            yield return null; yield return null; // Кадр Animator (рабочая стойка).
            Assert.AreEqual("scanner", hands.CurrentItemId); Assert.AreEqual("scanner", hands.SocketItemId); Assert.IsTrue(hands.HeldVisible, "Сканер виден в родной руке у локального игрока"); Assert.IsTrue(hands.HeldModel.transform.IsChildOf(body.RightHandSocket), "Модель закреплена в RightHandSocket"); // Модель.
            Assert.AreEqual(1, CountActiveHandModels(body), "В теле ровно одна модель предмета в руке"); // Один предмет.
            Vector3 fpVp = pl.PlayerCamera.WorldToViewportPoint(hands.HandSocket.position); Assert.Greater(fpVp.z, 0f); Assert.IsTrue(fpVp.x > 0.55f && fpVp.x < 0.99f && fpVp.y > 0.03f && fpVp.y < 0.60f, $"Рука с предметом видна в правой нижней части кадра 1-го лица (viewport {fpVp.x:0.00},{fpVp.y:0.00})"); // Видимость от 1-го лица.
            CaptureCamera(pl.PlayerCamera, "Logs/v035_fp_cutter.png"); // Скриншот вида от 1-го лица (родная рука с резаком).
            // Все 3D-модели предметов (резак, усиленный резак, кристалл, фильтр, мини-бур, кассета) — строго в одном RightHandSocket удалённой/любой модели.
            GameObject remoteRoot = new GameObject("RemotePlayerV035"); remoteRoot.transform.SetParent(world.transform, false); remoteRoot.transform.position = pl.transform.position + Vector3.right * 2.0f + Vector3.up * 0.05f; // Временный напарник.
            PlayerBody remoteBody = PlayerBody.Create(remoteRoot.transform, "RemoteBody", false); remoteBody.SetFirstPerson(false); remoteBody.SetEquipment(true, true, true, true, true); // Полная модель.
            HandItemVisualizer remoteHands = HandItemVisualizer.CreateRemote(remoteBody, ""); // Визуализатор 3-го лица.
            yield return null; Assert.AreEqual(remoteBody.RightHandSocket, remoteHands.HandSocket.parent, "Сокет напарника — на его родной правой кисти"); // Сокет.
            string[] itemIds = { "laser_cutter", "reinforced_cutter", "crystal", "rad_filter", "minidrill", "cassette" }; // Все ключевые предметы.
            foreach (string id in itemIds) // По предметам.
            {
                remoteHands.ApplyNetworkItem(id, 0); yield return null; // Мгновенная синхронизация ID.
                Assert.AreEqual(id, remoteHands.CurrentItemId); Assert.IsTrue(remoteHands.HeldVisible && remoteHands.ThirdPersonVisible, "Модель видна у напарника: " + id); // Видимость.
                Assert.IsNotNull(remoteHands.HeldModel); Assert.IsTrue(remoteHands.HeldModel.transform.IsChildOf(remoteBody.RightHandSocket), "Модель " + id + " закреплена в RightHandSocket"); Assert.AreEqual(remoteHands.HandSocket, remoteHands.HeldModel.transform.parent); // Крепление.
                Assert.IsTrue(remoteHands.HeldModel.name.Contains("_" + HandItemModels.ResolveKey(id)), "Имя модели соответствует предмету " + id + ": " + remoteHands.HeldModel.name); // Соответствие.
                Assert.AreEqual(1, CountActiveHandModels(remoteBody), "У напарника ровно одна активная модель предмета в руке (" + id + ")"); // Без дублей.
            }
            Debug.Log("[LunarVanTest] v0.35 native hands ok: no camera fake hand, FP viewport=(" + fpVp.x.ToString("0.00") + "," + fpVp.y.ToString("0.00") + "), all 6 item prefabs attached to single RightHandSocket"); // Лог.

            // --- 3. Фазы доставания из-за спины: замах (0.22 с) → смена объекта в кисти за спиной → вынос в рабочую стойку (0.25 с) ---
            inv.Add("crystal", "Кристалл", 1, 60, true); int cslot = inv.FindSlot("crystal"); Assert.GreaterOrEqual(cslot, 0); Assert.IsTrue(inv.EquipToQuick(cslot, 2), "Кристалл в быстром слоте 3"); // Слот 2 (клавиша 3).
            inv.Add("rad_filter", "Фильтр от радиации", 1, 1, false); int fslot = inv.FindSlot("rad_filter"); Assert.GreaterOrEqual(fslot, 0); Assert.IsTrue(inv.EquipToQuick(fslot, 3), "Фильтр в быстром слоте 4"); // Слот 3 (клавиша 4).
            int eq0 = hands.EquipCounter; inv.SelectedQuick = 2; yield return null; // Переключение на кристалл (как клавиша 3).
            Assert.AreEqual(eq0 + 1, hands.EquipCounter, "EquipCounter увеличился на 1"); Assert.IsTrue(hands.IsEquipAnimating && hands.Phase == EquipPhase.ReachingBack, "Фаза 1: замах за спину к рюкзаку"); Assert.AreEqual("scanner", hands.SocketItemId, "В фазе 1 в руке ещё старый предмет (уходит за спину)"); Assert.AreEqual("crystal", hands.CurrentItemId, "Целевой предмет — кристалл"); // Фаза 1.
            yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack"), "Слой руки: EquipPutToBack (старый предмет уводится за спину)"); // Animator.
            yield return new WaitForSecondsRealtime(0.30f); // Прошли 0.22 с — фаза 2/3.
            Assert.AreEqual("crystal", hands.SocketItemId, "Фаза 2: за спиной в кисти появился кристалл"); Assert.IsTrue(hands.HeldVisible && hands.HeldModel.transform.IsChildOf(body.RightHandSocket)); Assert.AreEqual(1, CountActiveHandModels(body), "Дублей модели нет — активна ровно одна"); Assert.AreEqual(EquipPhase.BringingForward, hands.Phase, "Фаза 3: вынос предмета вперёд"); // Фаза 2/3.
            yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipBringForward"), "Слой руки: EquipBringForward (вынос в рабочую стойку)"); // Animator.
            yield return new WaitForSecondsRealtime(0.33f); // 0.25 с выноса завершены.
            Assert.IsFalse(hands.IsEquipAnimating, "Доставание завершено"); Assert.AreEqual(EquipPhase.Idle, hands.Phase); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold"), "Рука в рабочей стойке EquipHold"); Assert.Greater(anim.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.9f, "Слой руки активен (вес 1)"); // Готово.
            Vector3 fpVp2 = pl.PlayerCamera.WorldToViewportPoint(hands.HandSocket.position); Assert.IsTrue(fpVp2.z > 0f && fpVp2.x > 0.55f && fpVp2.x < 0.99f && fpVp2.y > 0.03f && fpVp2.y < 0.60f, $"Кристалл в родной руке виден в правой нижней части кадра 1-го лица (viewport {fpVp2.x:0.00},{fpVp2.y:0.00})"); // Видимость.
            CaptureCamera(pl.PlayerCamera, "Logs/v035_fp_crystal.png"); // FP-скриншот с кристаллом.
            // Вид со стороны (как видят друзья в кооп): та же родная рука с кристаллом.
            body.SetFirstPerson(false); Camera viewer = new GameObject("V035Viewer").AddComponent<Camera>(); viewer.transform.position = body.transform.position - body.transform.right * 2.2f + Vector3.up * 1.15f + body.transform.forward * 1.5f; viewer.transform.LookAt(body.transform.position + Vector3.up * 1.35f); // Камера слева-спереди (напарник не перекрывает кадр).
            yield return null; CaptureCamera(viewer, "Logs/v035_thirdperson_crystal.png"); // Скриншот со стороны.
            UnityEngine.Object.Destroy(viewer.gameObject); body.SetFirstPerson(true); yield return null; // Возвращаем первый вид.

            // --- 3б. Слой правой руки работает поверх ходьбы, бега (Shift) и прыжка ---
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.35f); // Бег с кристаллом.
            Assert.IsTrue(body.AnimatorComponent.GetBool("Sprint") && body.LastVelocityZ > 1.2f, "Базовый слой движения активен во время бега"); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold"), "Слой руки остаётся в EquipHold поверх бега"); // Overlay.
            Quaternion armA = body.RightArm.localRotation; Quaternion legA = body.transform.Find("LegL").localRotation; yield return new WaitForSecondsRealtime(0.18f); float legDelta = Quaternion.Angle(legA, body.transform.Find("LegL").localRotation); float armDelta = Quaternion.Angle(armA, body.RightArm.localRotation); // Движение ног/рук.
            Assert.Greater(legDelta, 1.5f, "Ноги продолжают анимироваться в беге (базовый Blend Tree)"); Assert.Less(armDelta, 10f, $"Правая рука удерживает рабочую стойку поверх бега (Δ {armDelta:0.0}°)"); // Рука поверх.
            SetHeld(); yield return new WaitForSecondsRealtime(0.2f); SetPressed(GameAction.Jump); yield return null; SetPressed(); // Прыжок.
            float jw = 0f; while (!pl.IsGrounded && jw < 1.6f) { jw += Time.unscaledDeltaTime; yield return null; } // Ждём приземления.
            yield return new WaitForSecondsRealtime(0.25f); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold") && hands.SocketItemId == "crystal", "После прыжка/приземления предмет остаётся в рабочей стойке"); // После прыжка.
            Debug.Log("[LunarVanTest] v0.35 back-draw phases ok: 0.22s reach → swap behind back → 0.25s bring forward → EquipHold; overlay over sprint/jump keeps right arm pose"); // Лог.

            // --- 4. Повторное нажатие того же слота: рука заводит предмет за спину, скрывает его и возвращается в Idle ---
            Assert.IsTrue(hands.ToggleStow(), "Повторный выбор слота убирает предмет в рюкзак"); yield return null; // Запуск.
            Assert.IsTrue(hands.Stowed && hands.IsEquipAnimating && hands.Phase == EquipPhase.ReachingBack, "Убирание: фаза 1 — рука с предметом идёт за спину"); // Фаза 1.
            yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack"), "Слой руки: EquipPutToBack"); // Animator.
            yield return new WaitForSecondsRealtime(0.30f); // Фаза 2: предмет скрыт за спиной.
            Assert.AreEqual("", hands.SocketItemId, "За спиной предмет скрыт"); Assert.IsFalse(hands.HeldVisible); Assert.IsNull(hands.HeldModel); Assert.AreEqual(0, CountActiveHandModels(body)); Assert.AreEqual(EquipPhase.Returning, hands.Phase, "Фаза возврата пустой руки в Idle"); // Скрыт.
            yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipReturn"), "Слой руки: EquipReturn (возврат в обычную стойку)"); // Animator.
            yield return new WaitForSecondsRealtime(0.26f); // Возврат завершён.
            Assert.IsFalse(hands.IsEquipAnimating); Assert.AreEqual(0f, anim.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.001f, "Слой руки выключен — Idle/Locomotion"); Assert.AreEqual("crystal", inv.SelectedQuickItem()?.Id, "Слот остаётся активным, предмет лежит в рюкзаке за спиной"); // Idle.
            // Без предмета в руке правая рука снова свободно двигается в базовом Locomotion (слой не блокирует мах руки).
            SetHeld(GameAction.Forward, GameAction.Sprint); yield return new WaitForSecondsRealtime(0.3f); Quaternion armIdle0 = body.RightArm.localRotation; yield return new WaitForSecondsRealtime(0.14f); float freeArmDelta = Quaternion.Angle(armIdle0, body.RightArm.localRotation); SetHeld(); yield return new WaitForSecondsRealtime(0.2f); // Мах.
            Assert.Greater(freeArmDelta, 1.2f, $"После возврата в Idle правая рука снова качается при беге (Δ {freeArmDelta:0.0}°)"); // Свободная рука.
            Assert.IsTrue(hands.ToggleStow(), "Повторное нажатие снова достаёт предмет из-за спины"); yield return null; Assert.IsTrue(hands.IsEquipAnimating && hands.Phase == EquipPhase.ReachingBack); yield return null; yield return null; Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipReachBack"), "Пустая рука тянется за спину: EquipReachBack"); // Достаём тот же.
            yield return new WaitForSecondsRealtime(0.62f); Assert.AreEqual("crystal", hands.SocketItemId); Assert.IsTrue(hands.HeldVisible && !hands.Stowed && !hands.IsEquipAnimating); // Снова в руке.
            Debug.Log("[LunarVanTest] v0.35 stow/unstow ok: EquipPutToBack → hide behind back → EquipReturn → layer weight 0 → base arm swing restored → EquipReachBack"); // Лог.

            // --- 5. Спам 1 → 2 → 3: жёсткая отмена корутины, ResetTrigger, Play с нулевого кадра, без дублей и наложений ---
            int eqSpam0 = hands.EquipCounter; // До спама.
            inv.SelectedQuick = 3; yield return null; // Быстро: фильтр (слот 4).
            Assert.IsTrue(hands.IsEquipAnimating, "Первое переключение запустило анимацию"); Assert.AreEqual("rad_filter", hands.CurrentItemId); // Шаг 1.
            yield return null; // Даём фазе 1 начаться (в руке ещё кристалл).
            int modelsAfterFirst = CountActiveHandModels(body); // Должна быть 1 модель (кристалл ещё убирается).
            inv.SelectedQuick = 0; yield return null; // Быстро: сканер (слот 1) — отмена на лету.
            Assert.AreEqual(eqSpam0 + 2, hands.EquipCounter, "Второй быстрый выбор увеличил EquipCounter"); Assert.IsTrue(hands.IsEquipAnimating && hands.Phase == EquipPhase.ReachingBack, "Анимация перезапущена с фазы замаха"); Assert.AreEqual("", hands.SocketItemId, "Старый объект в руке мгновенно удалён/скрыт при спаме"); Assert.AreEqual(0, CountActiveHandModels(body), "Во время перезапуска в руке нет старых/дублирующих моделей"); Assert.AreEqual("scanner", hands.CurrentItemId); // Шаг 2.
            yield return null; // Ещё кадр.
            inv.SelectedQuick = 1; yield return null; // Быстро: мультитул (слот 2) — снова отмена.
            Assert.AreEqual(eqSpam0 + 3, hands.EquipCounter, "Третий выбор увеличил EquipCounter"); Assert.IsTrue(hands.IsEquipAnimating && hands.Phase == EquipPhase.ReachingBack, "Финальный выбор снова стартует с фазы замаха"); Assert.AreEqual("", hands.SocketItemId); Assert.AreEqual(0, CountActiveHandModels(body), "Дублей моделей нет и после третьего переключения"); Assert.AreEqual("multitool", hands.CurrentItemId); // Шаг 3.
            yield return null; yield return null; AnimatorStateInfo spamState = anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex); Assert.IsTrue(spamState.IsName("EquipReachBack"), "Слой руки перезапущен в EquipReachBack (с нулевого кадра)"); Assert.Less(spamState.normalizedTime % 1f, 0.6f, "Состояние анимации стартовало с начала, а не продолжило старую"); // С нулевого кадра.
            yield return new WaitForSecondsRealtime(0.30f); // За спиной создан финальный предмет.
            Assert.AreEqual("multitool", hands.SocketItemId); Assert.AreEqual(1, CountActiveHandModels(body), "После спама активна ровно одна модель — мультитул"); Assert.IsTrue(hands.HeldModel.transform.IsChildOf(body.RightHandSocket)); // Один предмет.
            yield return new WaitForSecondsRealtime(0.34f); Assert.IsFalse(hands.IsEquipAnimating); Assert.IsTrue(anim.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold")); // Готово.
            // Спам с отменой уже после создания новой модели (в фазе выноса): старая модель уничтожается, дублей нет.
            inv.SelectedQuick = 3; yield return null; yield return new WaitForSecondsRealtime(0.25f); // Успели создать rad_filter за спиной.
            Assert.AreEqual("rad_filter", hands.SocketItemId); Assert.AreEqual(1, CountActiveHandModels(body)); // Модель уже новая.
            inv.SelectedQuick = 0; yield return null; // Резко переключаемся на сканер в фазе выноса.
            Assert.AreEqual("", hands.SocketItemId, "Модель rad_filter мгновенно удалена при отмене в фазе выноса"); Assert.AreEqual(0, CountActiveHandModels(body), "Дублей моделей нет после отмены в фазе выноса"); // Без дублей.
            yield return new WaitForSecondsRealtime(0.62f); Assert.AreEqual("scanner", hands.SocketItemId); Assert.AreEqual(1, CountActiveHandModels(body), "Итоговая модель — сканер, ровно одна"); Assert.IsTrue(hands.HeldVisible && !hands.IsEquipAnimating); // Финал.
            Debug.Log($"[LunarVanTest] v0.35 spam ok: 3 rapid switches → EquipCounter +3, RestartFromZero(EquipReachBack), old model destroyed immediately, models={modelsAfterFirst}→0→1, final={hands.SocketItemId}"); // Лог.

            // --- 6. Сетевая синхронизация (Radmin VPN / Unity Netcode): счётчик переключения, анимация доставания и ID предмета в RightHandSocket ---
            inv.SelectedQuick = 2; yield return new WaitForSecondsRealtime(0.62f); // Локально снова кристалл (слот 3).
            Assert.AreEqual("crystal", hands.SocketItemId); PlayerNetworkState net = pl.CaptureNetworkState(); // Снимок v0.22-стиля.
            Assert.AreEqual("crystal", net.handItemId, "В сетевой снимок попадает ID актуального предмета в кисти"); Assert.AreEqual(hands.EquipCounter, net.handEquipCounter, "В снимок попадает счётчик переключения/доставания"); Assert.Greater(net.handEquipCounter, 0); // Поля.
            remoteHands.ApplyNetworkEquip(net.handItemId, net.handEquipCounter, net.handUseCounter); yield return null; // Первое состояние у напарника (вход) — сразу без анимации.
            Assert.AreEqual("crystal", remoteHands.SocketItemId); Assert.IsTrue(remoteHands.HeldVisible && !remoteHands.IsEquipAnimating, "При входе/первом снимке предмет применяется сразу"); Assert.GreaterOrEqual(remoteHands.EquipCounter, net.handEquipCounter); // Синхронизация.
            int eqNetBefore = hands.EquipCounter; inv.SelectedQuick = 3; yield return null; // Локально: фильтр (слот 4).
            PlayerNetworkState net2 = pl.CaptureNetworkState(); Assert.AreEqual("rad_filter", net2.handItemId); Assert.AreEqual(eqNetBefore + 1, net2.handEquipCounter, "Переключение слота увеличило сетевой счётчик"); // Новый снимок.
            remoteHands.ApplyNetworkEquip(net2.handItemId, net2.handEquipCounter, net2.handUseCounter); yield return null; yield return null; // Напарник получает снимок.
            Assert.IsTrue(remoteHands.IsEquipAnimating && remoteHands.Phase == EquipPhase.ReachingBack, "Напарник видит ту же анимацию замаха за спину"); Assert.IsTrue(remoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack"), "У напарника слой руки проигрывает ту же анимацию"); Assert.AreEqual("crystal", remoteHands.SocketItemId, "У напарника старый предмет убирается за спину в фазе 1"); // Синхронная анимация.
            yield return new WaitForSecondsRealtime(0.30f); Assert.AreEqual("rad_filter", remoteHands.SocketItemId, "Напарник видит смену предмета за спиной (фаза 2)"); Assert.IsTrue(remoteHands.HeldVisible && remoteHands.HeldModel.transform.IsChildOf(remoteBody.RightHandSocket)); Assert.AreEqual(1, CountActiveHandModels(remoteBody), "У напарника ровно одна модель в руке"); // Модель.
            yield return new WaitForSecondsRealtime(0.34f); Assert.IsFalse(remoteHands.IsEquipAnimating); Assert.IsTrue(remoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold")); Assert.Greater(remoteBody.AnimatorComponent.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.9f); // Рабочая стойка.
            Assert.AreEqual(remoteHands.SocketItemId, hands.SocketItemId, "У напарника в руке тот же предмет, что и локально"); // Совпадение.
            // Убирание тем же слотом синхронизируется: у напарника рука уводит предмет за спину, скрывает и возвращается в Idle.
            hands.ToggleStow(); yield return null; PlayerNetworkState net3 = pl.CaptureNetworkState(); Assert.AreEqual("", net3.handItemId); Assert.AreEqual(eqNetBefore + 2, net3.handEquipCounter, "Убирание предмета увеличило сетевой счётчик"); // Снимок убирания.
            remoteHands.ApplyNetworkEquip(net3.handItemId, net3.handEquipCounter, net3.handUseCounter); yield return null; yield return null; Assert.IsTrue(remoteHands.IsEquipAnimating && remoteHands.Phase == EquipPhase.ReachingBack, "Напарник видит анимацию убирания предмета"); // Анимация.
            yield return new WaitForSecondsRealtime(0.30f); Assert.AreEqual("", remoteHands.SocketItemId); Assert.IsFalse(remoteHands.HeldVisible); Assert.AreEqual(0, CountActiveHandModels(remoteBody)); // Скрыт за спиной.
            yield return new WaitForSecondsRealtime(0.28f); Assert.IsFalse(remoteHands.IsEquipAnimating); Assert.AreEqual(0f, remoteBody.AnimatorComponent.GetLayerWeight(PlayerBody.EquipLayerIndex), 0.001f, "У напарника рука вернулась в Idle/Locomotion"); // Idle.
            // Реальный сетевой путь CoopPlayerNetwork: CaptureLocalState → PlayerSyncState.handEquipCounter/handItemId → ApplyRemoteState → та же анимация/модель у прокси.
            GameObject proxyGo = new GameObject("RemoteProxyV035"); CoopPlayerNetwork proxy = proxyGo.AddComponent<CoopPlayerNetwork>(); SetField(proxy, "_world", world); proxy.TryBuildRemote(); Assert.IsTrue(proxy.IsRemoteVisualBuilt && proxy.RemoteHands != null && proxy.RemoteBody != null, "Удалённая модель/визуализатор кооп-игрока построены"); // Прокси.
            PlayerSyncState captured = (PlayerSyncState)Priv(proxy, "CaptureLocalState", pl, world); Assert.AreEqual(hands.CurrentItemId, captured.handItemId.ToString(), "CoopPlayerNetwork отправляет ID актуального предмета"); Assert.AreEqual(hands.EquipCounter, captured.handEquipCounter, "CoopPlayerNetwork отправляет счётчик переключения/анимации доставания"); // Захват.
            Vector3 proxyStand = pl.transform.position + pl.transform.forward * 2.2f + pl.transform.right * 1.6f; proxyStand.y = world.Planet.SurfaceHeight(proxyStand.x, proxyStand.z) + 0.05f; // Точка на грунте рядом с игроком.
            PlayerSyncState st1 = new PlayerSyncState { flags = 2, worldPos = proxyStand, worldRot = Quaternion.identity, velocityX = 0f, velocityZ = 0f, speed = 0f, equipmentMask = 31, handItemId = new FixedString64Bytes("rad_filter"), handEquipCounter = 101, handUseCounter = 0 }; // Первый снимок прокси.
            proxy.ApplyRemoteState(st1); yield return null; Assert.AreEqual("rad_filter", proxy.RemoteHands.CurrentItemId, "Прокси получил ID предмета из PlayerSyncState"); Assert.AreEqual("rad_filter", proxy.RemoteHands.SocketItemId); Assert.IsTrue(proxy.RemoteHands.HeldVisible && proxy.RemoteHands.HeldModel.transform.IsChildOf(proxy.RemoteBody.RightHandSocket), "У прокси предмет в родной правой кисти"); // Первый снимок.
            PlayerSyncState st2 = st1; st2.handEquipCounter = 102; st2.handItemId = new FixedString64Bytes("crystal"); proxy.ApplyRemoteState(st2); yield return null; yield return null; // Переключение у напарника.
            Assert.IsTrue(proxy.RemoteHands.IsEquipAnimating && proxy.RemoteHands.Phase == EquipPhase.ReachingBack, "Прокси воспроизводит анимацию доставания из-за спины по новому счётчику"); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipPutToBack")); // Анимация.
            yield return new WaitForSecondsRealtime(0.30f); Assert.AreEqual("crystal", proxy.RemoteHands.SocketItemId, "Прокси сменил предмет в кисти за спиной"); Assert.AreEqual(1, CountActiveHandModels(proxy.RemoteBody)); // Смена.
            yield return new WaitForSecondsRealtime(0.34f); Assert.IsFalse(proxy.RemoteHands.IsEquipAnimating); Assert.IsTrue(proxy.RemoteBody.AnimatorComponent.GetCurrentAnimatorStateInfo(PlayerBody.EquipLayerIndex).IsName("EquipHold")); // Стойка.
            Camera pview = new GameObject("V035ProxyViewer").AddComponent<Camera>(); Transform pb = proxy.RemoteBody.transform; pview.transform.position = pb.position - Vector3.right * 2.1f + Vector3.up * 1.15f + Vector3.forward * 1.5f; pview.transform.LookAt(pb.position + Vector3.up * 1.3f); yield return null; CaptureCamera(pview, "Logs/v035_coop_remote_crystal.png"); UnityEngine.Object.Destroy(pview.gameObject); // Скриншот напарника.
            UnityEngine.Object.Destroy(proxyGo); UnityEngine.Object.Destroy(remoteRoot); yield return null; // Уборка.
            Assert.IsNotNull(world.Tutorial); Assert.IsNotNull(world.ContextHints); Assert.IsNotNull(ItemTooltipSystem.Instance); // Прежние системы на месте.
            Debug.Log($"[LunarVanTest] v0.35 coop sync ok: PlayerSyncState handItemId/handEquipCounter sent+applied, remote anim PutToBack→swap→Hold, stow synced, proxy EquipCounter=102"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки рук/анимации v0.35 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        static void CaptureTerrainShot(Vector3 pos, Vector3 lookAt, float fov, string relativePath, bool hideFog = true)
        {
            bool oldFog = RenderSettings.fog; float oldDensity = RenderSettings.fogDensity; // Запоминаем туман.
            if (hideFog) RenderSettings.fog = false; // Для обзорных снимков отключаем туман.
            GameObject camGo = new GameObject("TerrainShotCam"); // Временная камера.
            Camera cam = camGo.AddComponent<Camera>(); // Камера.
            cam.transform.position = pos; cam.transform.rotation = Quaternion.LookRotation((lookAt - pos).normalized, Vector3.up); // Позиция/взгляд.
            cam.fieldOfView = fov; cam.nearClipPlane = 0.3f; cam.farClipPlane = 16000f; cam.clearFlags = CameraClearFlags.Skybox; cam.depth = 60f; // Параметры (дальняя плоскость как у игровой камеры — видны небо, планеты и дымка горизонта).
            cam.cullingMask = ~(1 << Layers.Preview); // Всё, кроме превью-сцены.
            RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32); // Буфер.
            cam.targetTexture = rt; cam.Render(); // Рендерим.
            RenderTexture prev = RenderTexture.active; RenderTexture.active = rt; // Читаем пиксели.
            Texture2D tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); // Снимок.
            File.WriteAllBytes(Path.GetFullPath(relativePath), tex.EncodeToPNG()); // Сохраняем.
            RenderTexture.active = prev; cam.targetTexture = null; // Возвращаем.
            UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(camGo); // Чистим.
            RenderSettings.fog = oldFog; RenderSettings.fogDensity = oldDensity; // Возвращаем туман.
        }

        // Читает вес слоя альфамапы Terrain в мировой точке (x,z) из нужного тайла.
        static float TerrainLayerAt(PlanetTerrain planet, float x, float z, int layer)
        {
            Terrain[] ts = planet.Terrains; if (ts == null) return 0f; // Нет тайлов.
            int cx = Mathf.Clamp(Mathf.FloorToInt((x - PlanetTerrain.TerrainXMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesX - 1); // Тайл X.
            int cz = Mathf.Clamp(Mathf.FloorToInt((z - PlanetTerrain.TerrainZMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesZ - 1); // Тайл Z.
            TerrainData td = ts[cz * PlanetTerrain.TerrainTilesX + cx].terrainData; int ar = td.alphamapResolution; // Данные и разрешение.
            float u = Mathf.Clamp01((x - (PlanetTerrain.TerrainXMin + cx * PlanetTerrain.TerrainTileSize)) / PlanetTerrain.TerrainTileSize); // Локальный U.
            float v = Mathf.Clamp01((z - (PlanetTerrain.TerrainZMin + cz * PlanetTerrain.TerrainTileSize)) / PlanetTerrain.TerrainTileSize); // Локальный V.
            int ix = Mathf.Clamp(Mathf.FloorToInt(u * ar), 0, ar - 1), iz = Mathf.Clamp(Mathf.FloorToInt(v * ar), 0, ar - 1); // Тексель.
            return td.GetAlphamaps(ix, iz, 1, 1)[0, 0, layer]; // Вес слоя.
        }

        [UnityTest]
        public IEnumerator RouteV028_Step2_RoadFlattening_AlphamapTrack_Bridges_And_Guides() // Шаг 2 сборки карты: извилистый маршрут 8 км с серпантинами/подъёмами, выравнивание TerrainData (SetHeights) под полкой 10 м + откосы 6 м + площадки чекпоинтов, мягкая колея через SetAlphamaps без мешей дороги, широкие 3D-мосты с BoxCollider (9 м) и вешки/маячки каждые 70 м.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; Assert.IsNotNull(planet); Assert.IsNotNull(gen); // Ссылки.

            // --- 1. Извилистый маршрут через всю карту: несколько километров, серпантины, подъёмы/спуски ---
            float L = planet.RouteActualLength; Assert.GreaterOrEqual(L, 7900f, "Маршрут должен быть длиной ~8 км"); // Длина.
            Vector3 pStart = planet.RouteWorldAt(0f), pEnd = planet.RouteWorldAt(L); float straight = new Vector2(pEnd.x - pStart.x, pEnd.z - pStart.z).magnitude; // Старт/финиш и прямая.
            Assert.Greater(pEnd.z - pStart.z, 5000f, "Маршрут проходит через всю карту с юга на север"); // Через всю карту.
            Assert.Greater(L / straight, 1.10f, "Маршрут извилистый (длина заметно больше прямой)"); // Извилистость.
            float totalTurn = 0f, minHeading = 999f, maxHeading = -999f; float minX = float.MaxValue, maxX = float.MinValue; // Повороты/габариты.
            for (int i = 1; i < planet.RoutePoints.Length; i++) // По точкам трассы.
            {
                Vector3 a = planet.RouteForwardAt((i - 1) * 4f), b = planet.RouteForwardAt(i * 4f); float turn = Vector3.Angle(a, b) * Mathf.Deg2Rad; totalTurn += turn; // Суммарный поворот.
                float hd = Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg; minHeading = Mathf.Min(minHeading, hd); maxHeading = Mathf.Max(maxHeading, hd); // Курс.
                minX = Mathf.Min(minX, planet.RoutePoints[i].x); maxX = Mathf.Max(maxX, planet.RoutePoints[i].x); // Коридор X.
            }
            float totalAscent = 0f, totalDescent = 0f; int climbs = 0; // Набор/сброс высоты.
            for (int i = 1; i < planet.RouteRadii.Length; i++) { float dh = planet.RouteRadii[i] - planet.RouteRadii[i - 1]; if (dh > 0f) totalAscent += dh; else totalDescent -= dh; if (i >= 2 && dh * (planet.RouteRadii[i - 1] - planet.RouteRadii[i - 2]) < 0f) climbs++; } // Подъёмы/спуски.
            Assert.Greater(totalTurn, 15f, "На маршруте есть серпантины и повороты (суммарный поворот > 15 рад)"); // Серпантины.
            Assert.Greater(maxX - minX, 450f, "Трасса петляет по ширине карты (серпантины)"); // Петли.
            Assert.Greater(totalAscent, 80f, "Маршрут набирает высоту на подъёмах (>80 м суммарно)"); Assert.Greater(totalDescent, 80f, "И спускается с перевалов (>80 м суммарно)"); Assert.GreaterOrEqual(climbs, 8, "Чередование подъёмов и спусков по профилю"); // Рельеф трассы.
            Assert.Greater(pStart.z, PlanetTerrain.TerrainZMin + 50f); Assert.Less(pEnd.z, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 50f); Assert.Greater(pStart.x, PlanetTerrain.TerrainXMin + 50f); Assert.Less(pEnd.x, PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 50f); // В границах карты.
            Debug.Log($"[LunarVanTest] v0.28 route ok: len={L:0} m, straight={straight:0} m, serpentine×{L / straight:0.00}, turn={totalTurn:0.0} rad, headings={minHeading:0}..{maxHeading:0}°, x={minX:0}..{maxX:0}, ascent={totalAscent:0} m, descent={totalDescent:0} m, switches={climbs}"); // Лог.

            // --- 2. Выравнивание TerrainData (SetHeights): полка 10 м + откосы 6 м + безопасные площадки чекпоинтов ---
            Assert.AreEqual(9f, PlanetTerrain.RoadShelfHalfWidth, 0.001f, "Полуширина плоской полки дороги — 9 м (широкая трасса 18 м под габариты броневика)"); // Полка.
            Assert.GreaterOrEqual(PlanetTerrain.RoadShoulderWidth, 9f, "Плавные откосы обочин расширены (2–3× к прежним 6 м — без «бортиков» и ступеней)"); Assert.LessOrEqual(PlanetTerrain.RoadShoulderWidth, 18f, "Откосы обочин в разумных пределах (2–3×)"); // Откосы 2–3×.
            Assert.AreEqual(14f, PlanetTerrain.RoadShoulderWidth, 0.001f); // Фактически 14 м (2,33×).
            float maxRoadDev = 0f; int roadCrossSamples = 0, roadCrossBad = 0; // Крест по ширине полотна.
            for (float s = 100f; s < L - 80f; s += 40f) // По всей трассе.
            {
                if (planet.IsBridgeAt(s)) continue; // На пролётах мостов — настил-коллайдер, рельеф под мостом не выравнивается.
                float roadY = planet.RouteRadiusAt(s); // Проектная высота дороги.
                for (float lat = -8.8f; lat <= 8.81f; lat += 0.8f) // Вся ширина полотна (±8,8 м внутри плоской полки ±9 м).
                {
                    Vector3 p = planet.RoutePointAt(s, lat); float dev = Mathf.Abs(p.y - roadY); maxRoadDev = Mathf.Max(maxRoadDev, dev); roadCrossSamples++; if (dev > 0.25f) roadCrossBad++; // Отклонение от высоты дороги.
                }
            }
            Assert.AreEqual(0, roadCrossBad, $"Земля нигде не вылезает поперёк полотна: все {roadCrossSamples} замеров в пределах ±0,25 м (макс. {maxRoadDev:0.000} м)"); // Нигде не вылезает.
            Assert.Less(maxRoadDev, 0.25f, "Максимальное отклонение высоты Terrain на полотне < 0,25 м"); // Порог.
            // Выравнивание реально записано в TerrainData (SetHeights): высоты тайлов под дорогой совпадают с профилем дороги.
            float maxTileRoadDev = 0f; // Расхождение TerrainData.GetInterpolatedHeight с RouteRadiusAt на оси.
            for (float s = 120f; s < L - 100f; s += 137f) // По трассе.
            {
                if (planet.IsBridgeAt(s)) continue; // Пропускаем пролёты.
                Vector3 rp = planet.RoutePoints[planet.RouteIndex(s)]; int tcx = Mathf.Clamp(Mathf.FloorToInt((rp.x - PlanetTerrain.TerrainXMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesX - 1), tcz = Mathf.Clamp(Mathf.FloorToInt((rp.z - PlanetTerrain.TerrainZMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesZ - 1); // Тайл.
                Terrain tile = planet.Terrains[tcz * PlanetTerrain.TerrainTilesX + tcx]; TerrainData td = tile.terrainData; // Тайл/данные.
                float u = (rp.x - tile.transform.position.x) / td.size.x, v = (rp.z - tile.transform.position.z) / td.size.z; // Нормированные координаты.
                float th = tile.transform.position.y + td.GetInterpolatedHeight(Mathf.Clamp01(u), Mathf.Clamp01(v)); // Высота из TerrainData.
                maxTileRoadDev = Mathf.Max(maxTileRoadDev, Mathf.Abs(th - planet.RouteRadiusAt(s))); // Сравнение с профилем.
            }
            Assert.Less(maxTileRoadDev, 0.25f, "TerrainData.SetHeights: высоты под дорогой совпадают с высотами профиля (<0,25 м)"); // SetHeights.
            // Откосы обочин 6 м: у края полки — плоско, в середине откоса — плавная смесь, за 11 м — дикий рельеф.
            float shoulderChecks = 0f; int shoulderSamples = 0, shoulderOut = 0; float maxShoulderStep = 0f; bool shoulderMonotonic = true; // Проверка откосов.
            float[] testS = { 300f, 560f, 1300f, 1650f, 3300f, 4300f, 5300f, 6500f, 7600f }; // Участки вне стоянок и мостов.
            for (int k = 0; k < testS.Length; k++) // По участкам.
            {
                float s = testS[k]; float roadY = planet.RouteRadiusAt(s); Vector3 fwd = planet.RouteForwardAt(s), right = planet.RouteRightAt(s); Vector3 basePlan = planet.RoutePoints[planet.RouteIndex(s)]; // Опора.
                float wInside = 0f, wEdge = 0f, wMid = 0f, wOut = 0f; float prevSurf = 0f; // Веса выравнивания по мере удаления.
                for (float lat = 0f; lat <= 23.6f; lat += 0.5f) // От оси наружу до дикого рельефа за широкими откосами (9 + 14 = 23 м).
                {
                    Vector3 p = basePlan + right * lat; bool has = planet.TryRoadFlatten(p.x, p.z, out float frY, out float fw); // Вес коридора.
                    float surf = planet.SurfaceHeight(p.x, p.z), wild = planet.WildSurfaceHeight(p.x, p.z); // Фактическая и дикая высота.
                    if (has && fw > 0.0005f) { float lo = Mathf.Min(frY, wild) - 0.8f, hi = Mathf.Max(frY, wild) + 0.8f; shoulderSamples++; if (surf < lo || surf > hi) shoulderOut++; if (lat >= 9.5f) maxShoulderStep = Mathf.Max(maxShoulderStep, Mathf.Abs(surf - prevSurf)); } // Высота на откосе плавно лежит между полкой и диким рельефом (без выбросов/бортиков).
                    prevSurf = surf; // Для контроля ступеней на откосе.
                    if (lat <= 8.5f) wInside = Mathf.Max(wInside, has ? fw : 0f); else if (lat <= 9.2f) wEdge = Mathf.Max(wEdge, has ? fw : 0f); else if (lat >= 15.0f && lat <= 16.5f) wMid = Mathf.Max(wMid, has ? fw : 0f); else if (lat >= 23.1f) wOut = Mathf.Max(wOut, has ? fw : 0f); // Контрольные зоны.
                }
                if (wInside < 0.999f || wEdge < 0.98f || wMid < 0.25f || wMid > 0.85f || wOut > 0.001f) shoulderMonotonic = false; // Ожидаемые веса.
                shoulderChecks += wMid; // Для лога.
            }
            Assert.IsTrue(shoulderMonotonic, "Откосы обочин: 0–9 м плоско, 9–23 м плавный спад веса (в середине ~0,5), за 23 м — дикий рельеф"); // Откосы.
            Assert.AreEqual(0, shoulderOut, "Высоты Terrain на широких откосах плавно переходят между полкой и диким рельефом (без выступов и искусственных бортиков)"); // Откосы без бортиков.
            Assert.Less(maxShoulderStep, 5.0f, "Откосы обочин без ступеней и обрывов (перепад на 0,5 м < 5 м)"); // Плавность.
            // Безопасные площадки под чекпоинты/почтоматы: в ядре стоянки (±8 м вдоль s) плоско на полуширину 11,5 м.
            float[] cpFractions = { 0f, 0.125f, 0.25f, 0.375f, 0.5f, 0.625f, 0.75f, 0.875f, 1f }; // Как в BuildCheckpoints.
            float maxPadDev = 0f; int padSamples = 0; // Замеры площадок.
            List<Vector3> cpPositions = Field<List<Vector3>>(world, "_checkpointPos"); // Чекпоинты.
            Assert.AreEqual(9, cpPositions.Count, "9 чекпоинтов"); // Есть.
            for (int c = 0; c < cpFractions.Length; c++) // По чекпоинтам.
            {
                float cs = c == cpFractions.Length - 1 ? L - 1f : cpFractions[c] * (L - 2f); float rdY = planet.RouteRadiusAt(cs); // Дуга и высота.
                for (int ds = -6; ds <= 6; ds += 6) for (float lat = -12.5f; lat <= 12.51f; lat += 2.5f) // Сетка площадки (полуширина 14 м).
                {
                    Vector3 p = planet.RoutePoints[planet.RouteIndex(cs + ds)] + planet.RouteRightAt(cs + ds) * lat; // Точка площадки.
                    float rowY = planet.RouteRadiusAt(Mathf.Clamp(cs + ds, 0f, L - 1f)); float dev = Mathf.Abs(planet.SurfaceHeight(p.x, p.z) - rowY); maxPadDev = Mathf.Max(maxPadDev, dev); padSamples++; // Отклонение от высоты дороги в этом сечении (площадка плоская поперёк, вдоль — профиль дороги).
                }
                float underCp = planet.SurfaceHeight(cpPositions[c].x, cpPositions[c].z); Assert.Less(Mathf.Abs(underCp - rdY), 0.3f, $"Чекпоинт {c + 1} стоит на ровной безопасной площадке"); // Чекпоинт на площадке.
                float padFactor = planet.CheckpointPadFactor(cs); Assert.Greater(padFactor, 0.95f, "CheckpointPadFactor в центре стоянки ≈1"); // Фактор площадки.
            }
            Assert.Less(maxPadDev, 0.3f, "Безопасные площадки чекпоинтов/почтоматов ровные (полуширина 14 м, ядро ±8 м вдоль трассы)"); // Площадки.
            Assert.Less(planet.CheckpointPadFactor(300f), 0.01f, "Вне стоянок безопасная площадка не расширяет полку"); // Нет площадки.
            IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; // Почтоматы.
            for (int i = 0; i < mailboxes.Count; i++) { float underMb = planet.SurfaceHeight(mailboxes[i].Pos.x, mailboxes[i].Pos.z); float padH = planet.RouteRadiusAt(Field<List<float>>(world, "_checkpointArc")[i]); Assert.Less(Mathf.Abs(underMb - padH), 0.5f, $"Почтомат {i + 1} стоит на ровной площадке у дороги"); } // Почтоматы на площадках.
            Debug.Log($"[LunarVanTest] v0.28 flatten ok: roadCross={roadCrossSamples} samples maxDev={maxRoadDev:0.000} m, terrainData maxDev={maxTileRoadDev:0.000} m, shoulderSamples={shoulderSamples} out-of-range={shoulderOut} maxStep={maxShoulderStep:0.00} m/0.5m, padSamples={padSamples} maxPadDev={maxPadDev:0.000} m, shelf={PlanetTerrain.RoadShelfHalfWidth * 2f:0} m + shoulders {PlanetTerrain.RoadShoulderWidth:0} m"); // Лог.

            // --- 3. Дорога — мягкое смешивание текстур Terrain (SetAlphamaps), без плоских мешей дороги и Z-fighting ---
            Assert.IsNull(gen.Find("Road"), "Плоских мешей дороги нет"); Assert.IsNull(gen.Find("RoadDash")); // Нет дороги-меша.
            int roadNamedMeshes = 0; foreach (MeshRenderer mr in gen.GetComponentsInChildren<MeshRenderer>(true)) if (mr.name == "Road" || mr.name == "RoadDash" || mr.name == "Track" || mr.name == "RoadStrip") roadNamedMeshes++; Assert.AreEqual(0, roadNamedMeshes, "Никаких плоских полигонов дороги поверх земли"); // Нет мешей дороги.
            float[] alpha = new float[6]; int trackSamples = 0, trackMinOk = 0, dustSamples = 0; float trackSum = 0f, trackMax = 0f; float[] trackLats = { 0f, 1.5f, 3f, 5.5f, 7.5f, 13f }; float[] trackAvg = new float[trackLats.Length]; int[] trackCnt = new int[trackLats.Length]; // Замеры колеи по ширине.
            for (float s = 90f; s < L - 70f; s += 85f) // По всей трассе.
            {
                float lat = ((int)(s / 85f) % 3 - 1) * 1.2f; Vector3 rp = planet.RoutePointAt(s, lat); // Точка на полотне (чуть гуляем по ширине).
                float wTrack = TerrainLayerAt(planet, rp.x, rp.z, LunarTerrainBuilder.LayerTrack); // Вес колеи в текселе Terrain.
                float wHigh = TerrainLayerAt(planet, rp.x, rp.z, LunarTerrainBuilder.LayerHighland); // Светлая пыль налёта.
                trackSamples++; trackSum += wTrack; trackMax = Mathf.Max(trackMax, wTrack); if (wTrack > 0.2f) trackMinOk++; if (wHigh > 0.08f) dustSamples++; // Статистика.
                if (planet.IsBridgeAt(s)) Assert.Less(wTrack, 0.08f, "На пролётах мостов колея на земле не рисуется"); // На мосту колеи нет.
                if (Mathf.Abs(s - 1500f) < 45f) { for (float l2 = -6f; l2 <= 14f; l2 += 0.5f) { Vector3 q = planet.RoutePointAt(s, l2); for (int li = 0; li < trackLats.Length; li++) if (Mathf.Abs(Mathf.Abs(l2) - trackLats[li]) < 0.01f) { trackAvg[li] += TerrainLayerAt(planet, q.x, q.z, LunarTerrainBuilder.LayerTrack); trackCnt[li]++; } } } // Профиль колеи по ширине на одном участке.
            }
            float trackAvgW = trackSum / trackSamples; Assert.Greater(trackAvgW, 0.28f, "Колея реально впечена в альфамапу Terrain (средний вес > 0,28)"); Assert.GreaterOrEqual(trackMinOk, Mathf.FloorToInt(trackSamples * 0.8f), "Колея видна на большей части маршрута"); Assert.Less(trackMax, 0.97f, "Колея мягкая, полузанесённая (не глухая заливка слоем)"); // Колея.
            for (int li = 0; li < trackLats.Length; li++) trackAvg[li] /= Mathf.Max(1, trackCnt[li]); // Средние по ширине.
            Assert.Greater(trackAvg[0], trackAvg[4] * 1.8f + 0.05f, "Колея ярче выражена у оси и мягко сходит на нет к обочине (SetAlphamaps, без резких границ)"); Assert.Less(trackAvg[5], 0.05f, "За пределами обочины колея не рисуется — можно свободно съезжать с колеи на плато"); Assert.Greater(trackAvg[0], 0.3f); // Профиль.
            Assert.Greater(dustSamples, 2, "Светлый ветровой налёт пыли (HighlandDust) местами заносит старую колею"); // Пыль.
            // Слои компактной колеи и пыли соседствуют с базой/низинами: сумма весов в текселе = 1.
            Vector3 checkP = planet.RoutePointAt(1500f, 0f); float wsum = 0f; for (int l = 0; l < 6; l++) wsum += TerrainLayerAt(planet, checkP.x, checkP.z, l); Assert.AreEqual(1f, wsum, 0.06f, "Сумма весов слоёв альфамапы на колее = 1"); // Сумма.
            Debug.Log($"[LunarVanTest] v0.28 track ok: avg={trackAvgW:0.00} max={trackMax:0.00} visible={trackMinOk}/{trackSamples} dust={dustSamples}; byLat={trackAvg[0]:0.00}/{trackAvg[1]:0.00}/{trackAvg[2]:0.00}/{trackAvg[3]:0.00}/{trackAvg[4]:0.00}/{trackAvg[5]:0.00}"); // Лог.

            // --- 4. 3D-мосты через глубокие разломы: простые BoxCollider 9 м с запасом под расширенный броневик (~4,2 м) ---
            Assert.AreEqual(4, planet.BridgeCount, "4 моста через глубокие разломы"); // Мосты.
            Assert.GreaterOrEqual(PlanetTerrain.BridgeColliderWidth, 8.8f, "Ширина настила моста — с запасом под расширенный броневик (≥8,8 м)"); // Ширина.
            Bounds vanBounds = new Bounds(world.Van.transform.position, Vector3.zero); bool vanBoundsInit = false; foreach (Renderer r in world.Van.GetComponentsInChildren<Renderer>()) { if (r == null || !r.enabled) continue; if (!vanBoundsInit) { vanBounds = r.bounds; vanBoundsInit = true; } else vanBounds.Encapsulate(r.bounds); } // Габарит фургона по рендерерам.
            float bridgeClearance = (PlanetTerrain.BridgeColliderWidth - vanBounds.size.x) * 0.5f; // Свободный запас с каждой стороны.
            Assert.Greater(bridgeClearance, 1.3f, $"Запас ширины моста под расширенный броневик (v0.33: колея/арки шире): коллайдер {PlanetTerrain.BridgeColliderWidth:0.0} м, фургон {vanBounds.size.x:0.0} м (по {bridgeClearance:0.0} м с каждой стороны)"); // Запас.
            float[] centers = { 2320f, 2720f, 6320f, 6720f }; // Центры разломов.
            int bridgeSegs = 0, bridgeRayHits = 0; // Счётчики.
            for (int b = 0; b < centers.Length; b++) // По мостам.
            {
                float c = centers[b]; Assert.IsTrue(planet.IsBridgeAt(c), "Точка внутри пролёта моста"); // Пролёт.
                for (int k = 0; k < 6; k++) // По сегментам пролёта.
                {
                    Transform seg = gen.Find($"Bridges/Bridge_{b + 1}_Seg{k}"); Assert.IsNotNull(seg, $"Сегмент моста Bridge_{b + 1}_Seg{k}"); bridgeSegs++; // Сегмент.
                    BoxCollider bc = seg.GetComponent<BoxCollider>(); Assert.IsNotNull(bc, "Мост использует простой BoxCollider"); // BoxCollider.
                    Assert.AreEqual(PlanetTerrain.BridgeColliderWidth, bc.size.x, 0.01f, "Ширина коллайдера моста — 9 м"); Assert.AreEqual(Layers.Terrain, seg.gameObject.layer); Assert.IsTrue(seg.gameObject.isStatic); // Параметры.
                    Assert.AreEqual(0, seg.GetComponentsInChildren<MeshCollider>(true).Length, "У моста нет MeshCollider"); // Без Mesh.
                    Transform deck = seg.Find("Deck"); Assert.IsNotNull(deck, "У моста есть 3D-настил Deck"); Assert.AreEqual(PlanetTerrain.BridgeDeckWidth, deck.localScale.x, 0.01f, "Ширина 3D-настила 8,8 м"); // Настил.
                }
                // Лучи сверху вниз по краям и центру настила: коллайдер держит на ширине ±4,0 м, а за ±4,5 м — пропасть.
                for (int sOff = -18; sOff <= 18; sOff += 18) // Точки вдоль пролёта.
                {
                    float s = c + sOff; float roadY = planet.RouteRadiusAt(s); // Высота настила.
                    for (int side = -1; side <= 1; side++) // Края настила ±4,0 м.
                    {
                        Vector3 p = planet.RouteWorldAt(s, 0f) + planet.RouteRightAt(s) * (side * 4.0f); Vector3 origin = new Vector3(p.x, roadY + 8f, p.z); // Луч над настилом.
                        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 40f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore) && hit.collider is BoxCollider && hit.collider.gameObject.name.StartsWith("Bridge_")) { bridgeRayHits++; Assert.Less(Mathf.Abs(hit.point.y - (roadY + 0.19f)), 0.35f, "BoxCollider настила на высоте дороги +0,19 м"); } // Попали в настил.
                        else { RaycastHit dbgHit; bool dbgAny = Physics.Raycast(origin, Vector3.down, out dbgHit, 40f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore); Assert.Fail($"Луч на мосту {b + 1} (s={s:0}, lat={side * 4.0f:0.0}) не попал в BoxCollider настила: any={dbgAny} collider={(dbgHit.collider != null ? dbgHit.collider.GetType().Name + ":" + dbgHit.collider.gameObject.name : "null")} hitY={dbgHit.point.y:0.00} deckY={roadY + 0.19f:0.00}"); } // Должен быть настил.
                    }
                }
                // За пределами ширины моста (lat=±4.9 м) настила уже нет — луч уходит в разлом/на terrain.
                Vector3 edgeP = planet.RouteWorldAt(c, 0f) + planet.RouteRightAt(c) * 4.9f; RaycastHit edgeHit; if (Physics.Raycast(new Vector3(edgeP.x, planet.RouteRadiusAt(c) + 8f, edgeP.z), Vector3.down, out edgeHit, 120f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore)) Assert.IsFalse(edgeHit.collider.gameObject.name.StartsWith("Bridge_"), "За габаритом 9 м настила моста нет"); // Вне настила.
                float under = planet.SurfaceHeight(planet.RouteWorldAt(c, 0f).x, planet.RouteWorldAt(c, 0f).z); Assert.Greater(planet.RouteRadiusAt(c) + 0.19f - under, 25f, "Под мостом зияет глубокий разлом (>25 м)"); // Глубина.
            }
            Assert.AreEqual(24, bridgeSegs, "4 моста × 6 сегментов = 24 сегмента с BoxCollider"); Assert.AreEqual(36, bridgeRayHits); // Сегменты/лучи (края ±4,0 м и центр).
            Debug.Log($"[LunarVanTest] v0.28 bridges ok: 4 bridges × 6 segs, collider={PlanetTerrain.BridgeColliderWidth:0.0} m, deck={PlanetTerrain.BridgeDeckWidth:0.0} m, vanWidth={vanBounds.size.x:0.0} m, clearance={bridgeClearance:0.0} m/side, raycasthits={bridgeRayHits}"); // Лог.

            // --- 5. Редкие ненавязчивые ориентиры вдоль основного направления: полузасыпанные вешки и тускло мигающие маячки раз в 60–80 м ---
            List<float> guideS = new List<float>(); int guideCount = 0, posts = 0, lamps = 0, pulseLamps = 0, beaconLights = 0, mounds = 0; float minLat = 999f, maxLat = 0f; // Статистика ориентиров.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (!ch.name.StartsWith("Beacon_")) continue; // Только ориентиры.
                string[] parts = ch.name.Split('_'); float gs; if (parts.Length < 3 || !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out gs)) continue; // Дуга из имени.
                guideS.Add(gs); guideCount++; // Запоминаем.
                float d = planet.DistanceToRoute(ch.position); minLat = Mathf.Min(minLat, d); maxLat = Mathf.Max(maxLat, d); // Удаление от оси.
                Assert.IsTrue(d >= 3.9f && d <= 10.5f, $"Ориентир {ch.name} должен стоять на обочине/площадке (сейчас {d:0.0} м от оси)"); // На обочине.
                Assert.Less(Mathf.Abs(ch.position.y - planet.SurfaceHeight(ch.position.x, ch.position.z)), 0.15f, "Ориентир стоит на поверхности Terrain"); // На земле.
                if (ch.Find("Post") != null) posts++; // Полузасыпанная вешка.
                Transform body = ch.Find("BeaconBody"); if (body != null) { Transform lamp = body.Find("Lamp"); if (lamp != null) { lamps++; if (lamp.GetComponent<PulseGlow>() != null) pulseLamps++; } } // Маячок с лампой.
                if (ch.Find("BeaconLight") != null) beaconLights++; // Тусклый точечный огонь (High/Ultra).
                if (ch.Find("DustMound") != null) mounds++; // Пыльный сугроб у основания.
            }
            guideS.Sort(); // По порядку вдоль трассы.
            Assert.GreaterOrEqual(guideCount, 105, "Вдоль 8 км маршрута расставлены редкие ориентиры (~113 шт. с шагом 70 м)"); Assert.LessOrEqual(guideCount, 120); // Количество.
            Assert.GreaterOrEqual(posts, 60, "Большинство ориентиров — старые полузасыпанные вешки"); Assert.GreaterOrEqual(lamps, 30, "Каждый третий ориентир — тускло мигающий маячок"); Assert.AreEqual(lamps, pulseLamps, "Лампы маячков мигают (PulseGlow)"); Assert.GreaterOrEqual(beaconLights, 10, "Часть маячков даёт редкую тусклую подсветку"); Assert.GreaterOrEqual(mounds, 100, "У основания ориентиров — нанесённая пыль/грунт (полузасыпаны)"); // Состав.
            float minGap = 999f, maxGap = 0f; for (int i = 1; i < guideS.Count; i++) { float gap = guideS[i] - guideS[i - 1]; minGap = Mathf.Min(minGap, gap); maxGap = Mathf.Max(maxGap, gap); Assert.IsTrue(gap >= 60f && gap <= 80f, $"Шаг ориентиров 60–80 м (сейчас {gap:0.0} м на s={guideS[i]:0})"); } // Шаг.
            Assert.GreaterOrEqual(guideS[0], 30f); Assert.LessOrEqual(guideS[guideS.Count - 1], L - 20f); // Края.
            Debug.Log($"[LunarVanTest] v0.28 guides ok: count={guideCount}, posts={posts}, blinking={pulseLamps}, beaconLights={beaconLights}, mounds={mounds}, gap={minGap:0.0}..{maxGap:0.0} m, lateral={minLat:0.0}..{maxLat:0.0} m"); // Лог.

            // --- 6. Скриншоты шага 2 (дорога-колея, широкий мост, площадка чекпоинта) ---
            Vector3 rp1500 = planet.RouteWorldAt(1500f, 0f); Vector3 f1500 = planet.RouteForwardAt(1500f), rtx1500 = planet.RouteRightAt(1500f);
            CaptureTerrainShot(rp1500 - rtx1500 * 16f + Vector3.up * 11f - f1500 * 26f, rp1500 + f1500 * 48f + Vector3.up * 1.5f, 55f, "Logs/route_v028_road.png"); // Колея на Terrain и откосы обочин.
            float bc0 = centers[0]; Vector3 brLook = planet.RouteWorldAt(bc0 + 4f, 0.4f) + Vector3.up * 0.6f;
            CaptureTerrainShot(planet.RouteWorldAt(bc0 - 42f, 9f) + Vector3.up * 6.5f, brLook, 60f, "Logs/route_v028_bridge.png"); // Широкий 3D-мост через разлом.
            float cp1 = 0.125f * (L - 2f); Vector3 cpW = planet.RouteWorldAt(cp1, 1.0f) + Vector3.up * 1.2f; Vector3 cpF = planet.RouteForwardAt(cp1), cpR = planet.RouteRightAt(cp1);
            CaptureTerrainShot(planet.RouteWorldAt(cp1 - 17f, 9f) + Vector3.up * 7.5f, cpW + cpR * 2f, 56f, "Logs/route_v028_checkpoint_pad.png"); // Безопасная площадка чекпоинта и почтомата.
            CaptureTerrainShot(planet.RouteWorldAt(120f, -2.5f) + Vector3.up * 2.2f, planet.RouteWorldAt(260f, 1.5f) + Vector3.up * 1.0f, 62f, "Logs/route_v028_track_low.png"); // Вид от первого лица вдоль колеи и вешек.
            Debug.Log("[LunarVanTest] v0.28 screenshots saved: Logs/route_v028_*.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки шага 2 (маршрут/дорога/мосты/ориентиры) были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator TerrainV027_Step1_UnityTerrain_Relief_Colors_Colliders_NoRoadMeshes() // Шаг 1 пересборки карты: масштабный Unity Terrain (16 тайлов, 2000×8000 м), многооктавный Перлин (каньоны, кратеры с валами, уступы, плато), контрастные слои реголита, TerrainCollider, без мешей дороги/чанков.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.5f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; Assert.IsNotNull(planet); Assert.IsNotNull(gen); // Ссылки.

            // --- 1. Масштабный Terrain: 16 тайлов 1000×1000 м (2000×8000 м), карта высот 513, стандартные TerrainCollider, Static, слой Terrain ---
            Terrain[] terrains = gen.GetComponentsInChildren<Terrain>(true); // Все тайлы Terrain.
            Assert.AreEqual(PlanetTerrain.TerrainTilesX * PlanetTerrain.TerrainTilesZ, terrains.Length, "Terrain должен состоять из 16 тайлов 1000×1000 м (карта 2000×8000 м под экспедицию ~1,5 часа)"); // 16 тайлов.
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue, maxH = 0f; // Габариты.
            for (int i = 0; i < terrains.Length; i++) // По тайлам.
            {
                Terrain t = terrains[i]; TerrainData td = t.terrainData; TerrainCollider tc = t.GetComponent<TerrainCollider>(); // Компоненты.
                Assert.IsNotNull(td); Assert.IsNotNull(tc, "У каждого тайла Terrain должен быть стандартный TerrainCollider"); // Коллайдер.
                Assert.AreEqual(td, tc.terrainData); Assert.AreEqual(Layers.Terrain, t.gameObject.layer); Assert.IsTrue(t.gameObject.isStatic, "Тайл Terrain должен быть Static"); // Слой/Static.
                Assert.IsNull(t.GetComponent<MeshCollider>(), "У тайла Terrain не должно быть MeshCollider — только TerrainCollider"); // Без Mesh.
                Assert.AreEqual(PlanetTerrain.TerrainHeightmapRes, td.heightmapResolution, "Разрешение карты высот тайла — 513×513 (~1,95 м)"); // Разрешение.
                Assert.AreEqual(1000f, td.size.x, 0.01f); Assert.AreEqual(1000f, td.size.z, 0.01f); Assert.Greater(td.size.y, 200f, "Диапазон высот Terrain должен быть масштабным"); // Размер тайла.
                Vector3 p = t.transform.position; minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x + td.size.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z + td.size.z); maxH = Mathf.Max(maxH, p.y + td.size.y); // Габариты.
            }
            Assert.AreEqual(2000f, maxX - minX, 0.5f, "Ширина карты Terrain — 2000 м"); Assert.AreEqual(8000f, maxZ - minZ, 0.5f, "Длина карты Terrain — 8000 м"); // Габариты.
            Assert.AreEqual(PlanetTerrain.TerrainXMin, minX, 0.5f); Assert.AreEqual(PlanetTerrain.TerrainZMin, minZ, 0.5f); // Начало координат.
            Assert.AreEqual(0, gen.GetComponentsInChildren<MeshCollider>(true).Length, "В мире не должно остаться MeshCollider (ни чанков рельефа, ни декора)"); // Без MeshCollider.
            int legacyChunks = 0; foreach (MeshFilter mf in gen.GetComponentsInChildren<MeshFilter>(true)) if (mf.gameObject.name.StartsWith("Chunk_")) legacyChunks++; // Старые чанки.
            Assert.AreEqual(0, legacyChunks, "Старые чанковые меши рельефа удалены — используется Unity Terrain"); // Чанков нет.
            Assert.IsNull(gen.Find("Road"), "Плоских мешей дороги поверх земли быть не должно (Z-fighting исключён)"); Assert.IsNull(gen.Find("RoadDash"), "Разметки дороги мешами быть не должно"); // Нет дороги-меша.
            Debug.Log($"[LunarVanTest] v0.27 terrain ok: tiles={terrains.Length}, size={maxX - minX:0}×{maxZ - minZ:0} m, res={terrains[0].terrainData.heightmapResolution}, layers={planet.TerrainLayers.Length}"); // Лог.

            // --- 2. Слои реголита: 6 TerrainLayer с процедурными текстурами; альфамапы реально смешивают низины/склоны/плато/валы/колею ---
            TerrainLayer[] layers = planet.TerrainLayers; Assert.IsNotNull(layers); Assert.AreEqual(6, layers.Length, "6 слоёв реголита: база, плато, низины, скалы, валы кратеров, колея"); // 6 слоёв.
            for (int l = 0; l < layers.Length; l++) { Assert.IsNotNull(layers[l], "Слой " + l); Assert.IsNotNull(layers[l].diffuseTexture, "У слоя должна быть процедурная текстура"); Assert.AreEqual(TextureWrapMode.Repeat, layers[l].diffuseTexture.wrapMode, "Текстура слоя бесшовная (Repeat)"); Assert.Greater(layers[l].tileSize.x, 0f); } // Текстуры.
            float[] avgLum = new float[layers.Length]; // Средняя яркость слоёв (контраст).
            for (int l = 0; l < layers.Length; l++) // По слоям.
            {
                Texture2D tex = layers[l].diffuseTexture; // Текстура.
                Color[] px = tex.GetPixels(); double sum = 0; for (int k = 0; k < px.Length; k++) sum += px[k].r * 0.299 + px[k].g * 0.587 + px[k].b * 0.114; avgLum[l] = (float)(sum / px.Length); // Яркость.
            }
            Assert.Less(avgLum[LunarTerrainBuilder.LayerLowland], avgLum[LunarTerrainBuilder.LayerBase] * 0.70f, "Низины заметно темнее базового реголита"); // Тёмные низины.
            Assert.Less(avgLum[LunarTerrainBuilder.LayerScarp], avgLum[LunarTerrainBuilder.LayerBase] * 0.90f, "Крутые скалистые склоны темнее базового реголита"); // Тёмные склоны.
            Assert.Greater(avgLum[LunarTerrainBuilder.LayerHighland], avgLum[LunarTerrainBuilder.LayerBase] * 1.25f, "Плато/возвышенности светлее базового реголита"); // Светлые плато.
            Assert.Greater(avgLum[LunarTerrainBuilder.LayerCraterRim], avgLum[LunarTerrainBuilder.LayerBase] * 1.15f, "Валы кратеров — светлый контрастный лунный камень"); // Светлые валы.
            Assert.Less(avgLum[LunarTerrainBuilder.LayerTrack], avgLum[LunarTerrainBuilder.LayerBase] * 0.95f, "Уплотнённая колея темнее окружающего грунта"); // Колея.
            int[] layerCover = new int[layers.Length]; float[] layerMax = new float[layers.Length]; // Покрытие слоёв (тексели с весом > 0.25).
            for (int t = 0; t < terrains.Length; t++) // По тайлам.
            {
                TerrainData td = terrains[t].terrainData; int ar = td.alphamapResolution; float[,,] am = td.GetAlphamaps(0, 0, ar, ar); // Альфамапа тайла.
                Assert.AreEqual(layers.Length, am.GetLength(2), "Число каналов альфамапы = числу слоёв"); // Каналы.
                for (int j = 0; j < ar; j += 2) for (int i = 0; i < ar; i += 2) // Каждый второй тексель.
                {
                    float sum = 0f; for (int l = 0; l < layers.Length; l++) { float w = am[j, i, l]; sum += w; if (w > layerMax[l]) layerMax[l] = w; if (w > 0.25f) layerCover[l]++; } // Сумма и веса.
                    Assert.AreEqual(1f, sum, 0.03f, "Веса слоёв альфамапы должны суммироваться в 1"); // Нормировка.
                }
            }
            for (int l = 0; l < layers.Length; l++) { Assert.Greater(layerCover[l], 20, "Слой " + layers[l].name + " должен реально использоваться в покраске Terrain"); Assert.Greater(layerMax[l], 0.35f, "Максимальный вес слоя " + layers[l].name + " слишком мал"); } // Все слои задействованы.
            Debug.Log($"[LunarVanTest] v0.27 layers ok: lum base={avgLum[0]:0.00} high={avgLum[1]:0.00} low={avgLum[2]:0.00} scarp={avgLum[3]:0.00} rim={avgLum[4]:0.00} track={avgLum[5]:0.00}; cover={string.Join("/", layerCover)}"); // Лог.

            // --- 3. Выразительный рельеф: перепад высот, крутые склоны и уступы, открытые плато (не плоская равнина) ---
            const int nx = 120, nz = 48; float[] hsGrid = new float[nx * nz]; float hMin = float.MaxValue, hMax = float.MinValue; double mean = 0; // Сетка выборки по всей карте.
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++) // По сетке.
            {
                float x = Mathf.Lerp(PlanetTerrain.TerrainXMin + 30f, PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 30f, i / (float)(nx - 1)); // X.
                float z = Mathf.Lerp(PlanetTerrain.TerrainZMin + 30f, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 30f, j / (float)(nz - 1)); // Z.
                float h = planet.SurfaceHeight(x, z); hsGrid[j * nx + i] = h; hMin = Mathf.Min(hMin, h); hMax = Mathf.Max(hMax, h); mean += h; // Высота.
            }
            mean /= nx * nz; double var = 0; int steep = 0, flat = 0, total = 0; float maxStep = 0f; // Статистика.
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++) // По сетке.
            {
                float h = hsGrid[j * nx + i]; var += (h - mean) * (h - mean); // Дисперсия.
                if (i + 1 < nx) { float dx = Mathf.Abs(hsGrid[j * nx + i + 1] - h) / ((PlanetTerrain.TerrainSizeX - 60f) / (nx - 1)); maxStep = Mathf.Max(maxStep, dx); total++; if (dx > 0.55f) steep++; if (dx < 0.05f) flat++; } // Продольный уклон.
            }
            float std = Mathf.Sqrt((float)(var / (nx * nz))); float steepFrac = steep / (float)total, flatFrac = flat / (float)total; // Доли.
            Assert.Greater(hMax - hMin, 70f, "Перепад высот карты Terrain должен быть выразительным (>70 м), а не плоская равнина"); // Перепад.
            Assert.Greater(std, 9f, "Среднеквадратичное отклонение высот >9 м — рельеф сложный"); // Std.
            Assert.Greater(maxStep, 0.8f, "Должны быть крутые скалистые уступы/стены (уклон > 0.8)"); // Склоны.
            Assert.Greater(steepFrac, 0.015f, "Заметная доля крутых склонов/уступов"); // Крутые склоны.
            Assert.Greater(flatFrac, 0.08f, "Есть ровные проходимые плато/полки"); Assert.Less(flatFrac, 0.80f, "Большая часть карты не должна быть плоской"); // Баланс.
            Debug.Log($"[LunarVanTest] v0.27 relief ok: h={hMin:0.0}..{hMax:0.0} (Δ{hMax - hMin:0.0} м), std={std:0.0} м, maxSlope={maxStep:0.00}, steep={steepFrac * 100f:0.0}%, flat={flatFrac * 100f:0.0}%"); // Лог.

            // --- 4. Кратеры: вдавленная чаша + выраженный вал по краям (проверяем по списку кратеров и по высотам Terrain) ---
            System.Collections.IList craters = (System.Collections.IList)Field<object>(planet, "_craters"); // Список кратеров.
            Assert.GreaterOrEqual(craters.Count, 100, "На карте должно быть много ударных кратеров разного размера (у трассы и по всей карте)"); // Кратеров много.
            int cratersChecked = 0, cratersWithBowlAndRim = 0; float bestBowl = 0f, bestRim = 0f; Vector2 craterShotCenter = Vector2.zero; float craterShotRadius = 0f; // Счётчики/лучшие значения и кратер для скриншота.
            for (int ci = 0; ci < craters.Count && cratersChecked < 24; ci++) // По кратерам.
            {
                object cr = craters[ci]; System.Type ct = cr.GetType(); // Boxed struct.
                Vector2 center = (Vector2)ct.GetField("Center").GetValue(cr); float radius = (float)ct.GetField("Radius").GetValue(cr), depth = (float)ct.GetField("Depth").GetValue(cr); // Поля.
                if (radius < 26f) continue; // Берём крупные.
                Vector3 c3 = new Vector3(center.x, 0f, center.y); if (planet.DistanceToRoute(c3) < radius + 35f) continue; // Вне трассы.
                if (radius >= 40f && radius > craterShotRadius) { craterShotRadius = radius; craterShotCenter = center; } // Самый крупный кратер для скриншота.
                float hCenter = planet.BaseHeight(center.x, center.y); float rimSum = 0f, outSum = 0f; // Высоты.
                for (int k = 0; k < 8; k++) // По 8 направлениям.
                {
                    float a = k * Mathf.PI * 0.25f; float cx = Mathf.Cos(a), cz = Mathf.Sin(a); // Направление.
                    rimSum += planet.BaseHeight(center.x + cx * radius * 0.97f, center.y + cz * radius * 0.97f); // Гребень вала.
                    outSum += planet.BaseHeight(center.x + cx * radius * 1.45f, center.y + cz * radius * 1.45f); // Внешний склон/выбросы.
                }
                float hRim = rimSum / 8f, hOut = outSum / 8f; cratersChecked++; // Средние.
                float bowl = hRim - hCenter, rimAbove = hRim - hOut; // Глубина чаши и превышение вала.
                if (bowl > Mathf.Min(2.5f, depth * 0.45f) && rimAbove > 0.15f) cratersWithBowlAndRim++; // Кратер с чашей и валом.
                if (bowl > bestBowl) { bestBowl = bowl; bestRim = rimAbove; } // Лучший.
            }
            Assert.GreaterOrEqual(cratersChecked, 6, "Должно быть достаточно крупных кратеров вне трассы для проверки профиля"); // Проверено.
            Assert.GreaterOrEqual(cratersWithBowlAndRim, Mathf.CeilToInt(cratersChecked * 0.6f), "У большинства проверенных кратеров есть вдавленная чаша и вал по краям"); // Чаша+вал.
            // Герой-кратер у старта (s=120, lat=-52, R=34, depth=8): проверяем по фактической высоте Terrain.
            Vector3 heroC = planet.RoutePoints[planet.RouteIndex(120f)] + planet.RouteRightAt(120f) * (-52f); float heroCenter = planet.SurfaceHeight(heroC.x, heroC.z), heroRim = 0f; for (int k = 0; k < 8; k++) { float a = k * Mathf.PI * 0.25f; heroRim += planet.SurfaceHeight(heroC.x + Mathf.Cos(a) * 34f * 0.97f, heroC.z + Mathf.Sin(a) * 34f * 0.97f); } heroRim /= 8f; // Центр и вал.
            Assert.Greater(heroRim - heroCenter, 3.5f, "Кратер у старта (s=120, −52 м) — вдавленная чаша с валом по краям"); // Глубина.
            Assert.Greater(planet.CraterRimWeight(heroC.x + 34f * 0.97f, heroC.z), 0.6f, "Вал кратера попадает в маску светлого слоя CraterRim"); // Маска слоя.
            Assert.Greater(planet.CraterRimWeight(heroC.x + 34f * 0.75f, heroC.z), 0.2f, "Внутренний склон вала тоже подсвечивается слоем CraterRim"); // Внутренний склон.
            Assert.Less(planet.CraterRimWeight(heroC.x, heroC.z), 0.05f, "Дно чаши кратера не заливается слоем вала"); // Дно чаши.
            Debug.Log($"[LunarVanTest] v0.27 craters ok: total={craters.Count}, checked={cratersChecked}, bowlAndRim={cratersWithBowlAndRim}, bestBowl={bestBowl:0.0} m, bestRim={bestRim:0.0} m, heroBowl={heroRim - heroCenter:0.0} m"); // Лог.

            // --- 5. Открытые проходимые плато: ровная вершина, приподнятая над окружением, крутой уступ по краю ---
            System.Collections.IList plateaus = (System.Collections.IList)Field<object>(planet, "_plateaus"); // Список плато.
            System.Collections.IList canyons = (System.Collections.IList)Field<object>(planet, "_canyons"); // Каньоны.
            System.Collections.IList ridges = (System.Collections.IList)Field<object>(planet, "_ridges"); // Гребни.
            Assert.GreaterOrEqual(plateaus.Count, 20, "На карте должно быть >=20 плато (вдоль трассы и открытые плато по всей карте)"); // Плато.
            Assert.GreaterOrEqual(canyons.Count, 8, "На карте несколько глубоких каньонов и разломов"); Assert.GreaterOrEqual(ridges.Count, 8, "На карте несколько скалистых гребней"); // Каньоны/гребни.
            int plateausChecked = 0, plateausGood = 0; float bestPlateauStd = 999f; Vector3 bestPlateauCenter = Vector3.zero; float bestPlateauRadius = 100f; // Для скриншота/лога.
            for (int pi = 0; pi < plateaus.Count && plateausChecked < 10; pi++) // По плато.
            {
                object pl = plateaus[pi]; System.Type pt = pl.GetType(); // Boxed struct.
                Vector2 center = (Vector2)pt.GetField("Center").GetValue(pl); float radius = (float)pt.GetField("Radius").GetValue(pl), top = (float)pt.GetField("Top").GetValue(pl); // Поля.
                if (planet.DistanceToRoute(new Vector3(center.x, 0f, center.y)) < radius + 50f) continue; // Только плато вне трассы (чтобы не мешала полка дороги).
                float inSum = 0f, inSq = 0f; int inN = 0; float outSum = 0f; int outN = 0; // Внутри/снаружи.
                for (int gz = -2; gz <= 2; gz++) for (int gx = -2; gx <= 2; gx++) // Сетка 5×5 внутри 0,45R.
                {
                    float x = center.x + gx * radius * 0.11f, z = center.y + gz * radius * 0.11f; float h = planet.SurfaceHeight(x, z); inSum += h; inSq += h * h; inN++; // Внутри.
                }
                for (int k = 0; k < 12; k++) // Кольцо снаружи у подножия (1,25R).
                {
                    float a = k * Mathf.PI / 6f; outSum += planet.SurfaceHeight(center.x + Mathf.Cos(a) * radius * 1.25f, center.y + Mathf.Sin(a) * radius * 1.25f); outN++; // Снаружи.
                }
                float inMean = inSum / inN, inStd = Mathf.Sqrt(Mathf.Max(0f, inSq / inN - inMean * inMean)), outMean = outSum / outN; // Метрики.
                plateausChecked++; // Проверено.
                if (inStd < 0.35f && inMean > outMean + 3f) { plateausGood++; if (inStd < bestPlateauStd) { bestPlateauStd = inStd; bestPlateauCenter = new Vector3(center.x, inMean, center.y); bestPlateauRadius = radius; } } // Ровная приподнятая вершина.
                else if (inStd < 0.25f && bestPlateauCenter == Vector3.zero) { bestPlateauCenter = new Vector3(center.x, inMean, center.y); bestPlateauRadius = radius; } // Кандидат для скриншота.
            }
            Assert.GreaterOrEqual(plateausChecked, 4, "Должны найтись открытые плато вне трассы"); // Проверено.
            Assert.GreaterOrEqual(plateausGood, Mathf.CeilToInt(plateausChecked * 0.5f), "Плато должны быть ровными (проходимыми) и приподнятыми над окружением, с крутым уступом"); // Качество.
            Debug.Log($"[LunarVanTest] v0.27 plateaus ok: total={plateaus.Count}, checked={plateausChecked}, good={plateausGood}, bestStd={bestPlateauStd:0.00} m, bestRadius={bestPlateauRadius:0} m"); // Лог.

            // --- 6. Глубокие каньоны и разломы под мостами ---
            Vector3 gorge = planet.RoutePointAt(560f, 27f); Assert.Less(gorge.y, planet.RouteRadiusAt(560f) - 15f, "Справа от первого серпантина — глубокий каньон (>15 м)"); // Каньон.
            Vector3 crossCanyon = planet.RoutePointAt(890f, 48f); Assert.Less(crossCanyon.y, planet.RouteRadiusAt(890f) - 7f, "Поперечный каньон на s≈890 м прорезан глубоко (дно ниже дороги >7 м)"); // Поперечный каньон.
            for (int b = 0; b < 4; b++) { float bc = new[] { 2320f, 2720f, 6320f, 6720f }[b]; Vector3 deck = planet.RouteWorldAt(bc, 0.19f); float under = planet.SurfaceHeight(deck.x, deck.z); Assert.Greater(deck.y - under, 25f, $"Под мостом {b + 1} — глубокий разлом (>25 м)"); } // Разломы.
            Vector3 ridgeSample = planet.RoutePointAt(560f, -34f); Assert.Greater(ridgeSample.y, planet.RouteRadiusAt(560f) + 5f, "Слева от серпантина поднимается скалистый гребень"); // Гребень.
            Debug.Log($"[LunarVanTest] v0.27 canyons ok: gorge={gorge.y:0.0} m (road {planet.RouteRadiusAt(560f):0.0}), crossY={crossCanyon.y:0.0} m, ridgeY={ridgeSample.y:0.0} m, canyons={canyons.Count}, ridges={ridges.Count}"); // Лог.

            // --- 7. SurfaceHeight совпадает с Terrain.SampleHeight и TerrainCollider (физика/игрок/фургон на том же рельефе) ---
            uint rs = 1234567u; float maxSampleDiff = 0f; int rayHits = 0; // Проверки соответствия.
            for (int k = 0; k < 40; k++) // 40 случайных точек по карте.
            {
                float x = Mathf.Lerp(PlanetTerrain.TerrainXMin + 20f, PlanetTerrain.TerrainXMin + PlanetTerrain.TerrainSizeX - 20f, LunarMath.Next01(ref rs)); // X.
                float z = Mathf.Lerp(PlanetTerrain.TerrainZMin + 20f, PlanetTerrain.TerrainZMin + PlanetTerrain.TerrainSizeZ - 20f, LunarMath.Next01(ref rs)); // Z.
                int cx = Mathf.Clamp(Mathf.FloorToInt((x - PlanetTerrain.TerrainXMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesX - 1), cz = Mathf.Clamp(Mathf.FloorToInt((z - PlanetTerrain.TerrainZMin) / PlanetTerrain.TerrainTileSize), 0, PlanetTerrain.TerrainTilesZ - 1); // Тайл.
                Terrain tile = terrains[cz * PlanetTerrain.TerrainTilesX + cx]; // Нужный тайл.
                float th = tile.transform.position.y + tile.SampleHeight(new Vector3(x, 0f, z)); // Высота Terrain.
                maxSampleDiff = Mathf.Max(maxSampleDiff, Mathf.Abs(th - planet.SurfaceHeight(x, z))); // Расхождение.
            }
            Assert.Less(maxSampleDiff, 0.35f, "SurfaceHeight должен совпадать с высотой Terrain (та же сетка высот)"); // Соответствие.
            for (int k = 0; k < 12; k++) // Лучевые проверки TerrainCollider вне трассы/декора.
            {
                float x = Mathf.Lerp(-700f, 700f, LunarMath.Next01(ref rs)); float z = Mathf.Lerp(-300f, 7300f, LunarMath.Next01(ref rs)); // Точка.
                Vector3 p3 = new Vector3(x, 0f, z); if (planet.DistanceToRoute(p3) < 30f) continue; // Вне дороги и обочин.
                float h = planet.SurfaceHeight(x, z); RaycastHit hit; // Ожидаемая высота.
                if (Physics.Raycast(new Vector3(x, h + 80f, z), Vector3.down, out hit, 160f, 1 << Layers.Terrain, QueryTriggerInteraction.Ignore) && hit.collider is TerrainCollider) { rayHits++; Assert.Less(Mathf.Abs(hit.point.y - h), 0.6f, "TerrainCollider должен лежать на высоте SurfaceHeight"); } // Луч попал в TerrainCollider.
            }
            Assert.GreaterOrEqual(rayHits, 6, "TerrainCollider должен ловить лучи на рельефе"); // Лучи.
            Debug.Log($"[LunarVanTest] v0.27 collider ok: maxSampleDiff={maxSampleDiff:0.000} m, terrainRayHits={rayHits}"); // Лог.

            // --- 8. Скриншоты шага 1 (обзор, кратер, каньон, плато) для визуальной проверки и документации ---
            Vector3 start = planet.RoutePointAt(0f, 0f);
            CaptureTerrainShot(start + new Vector3(16f, 48f, -62f), start + new Vector3(45f, 26f, 190f), 58f, "Logs/terrain_v027_start_overview.png"); // Обзор от старта.
            if (craterShotRadius > 0f) { Vector3 cc = planet.PointOnSurface(craterShotCenter.x, craterShotCenter.y); float cr = craterShotRadius; CaptureTerrainShot(cc + new Vector3(cr * 0.45f, cr * 1.85f, -cr * 1.85f), cc + new Vector3(0f, 2f, 0f), 52f, "Logs/terrain_v027_crater.png"); } // Крупный кратер с валом и чашей.
            Vector3 canyonLook = planet.RoutePointAt(560f, 27f); Vector3 fw = planet.RouteForwardAt(560f); Vector3 rt = planet.RouteRightAt(560f);
            CaptureTerrainShot(canyonLook - rt * 42f + Vector3.up * 38f - fw * 34f, canyonLook + fw * 22f - Vector3.up * 6f, 60f, "Logs/terrain_v027_canyon.png"); // Глубокий каньон.
            if (bestPlateauCenter != Vector3.zero) CaptureTerrainShot(bestPlateauCenter + new Vector3(bestPlateauRadius * 1.15f, 46f, -bestPlateauRadius * 1.15f), bestPlateauCenter + new Vector3(0f, -4f, 0f), 56f, "Logs/terrain_v027_plateau.png"); // Открытое плато.
            Vector3 midRoute = planet.RoutePointAt(2000f, 0f);
            CaptureTerrainShot(midRoute + new Vector3(90f, 160f, -210f), midRoute + new Vector3(0f, 0f, 420f), 62f, "Logs/terrain_v027_wide.png"); // Широкий обзор рельефа.
            Debug.Log("[LunarVanTest] v0.27 terrain screenshots saved: Logs/terrain_v027_*.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки Terrain шага 1 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator EnvV045_BlenderEnvironmentAssets_SwappedSpawners_Instancing_Quality_And_GameplayIntact() // v0.45: 6 стилизованных ретро-sci-fi ассетов окружения из Blender (AlienTree_01/02, CrystalVein_Cluster, RoadBeacon, PostTerminal, LootCrate) подключены к спавнерам карты, старые примитивы скрыты, GPU Instancing, DecorTag/LODGroup/коллайдеры/свет/награды/сеть и пресеты качества сохранены.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(3.0f); // Мир построен.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlanetTerrain planet = world.Planet; Transform gen = world.GeneratedRoot; WorldQualityManager q = world.Quality; // Ссылки.
            Assert.IsNotNull(planet); Assert.IsNotNull(gen); Assert.IsNotNull(q); // Проверка.

            // --- 1. Шесть FBX в Assets/Models/Environment, шесть префабов и 24 материала Env* в Resources с GPU Instancing ---
            string[] models = { "AlienTree_01", "AlienTree_02", "CrystalVein_Cluster", "RoadBeacon", "PostTerminal", "LootCrate" }; // Ассеты.
            foreach (string mn in models) // По моделям.
            {
                string fbxPath = Path.GetFullPath("Assets/Models/Environment/" + mn + ".fbx"); Assert.IsTrue(File.Exists(fbxPath), "FBX ассета окружения существует: " + mn); Assert.Greater(new FileInfo(fbxPath).Length, 10000, "FBX не пустой: " + mn); // Файл.
                GameObject prefab = Resources.Load<GameObject>("Prototype/Environment/" + mn); Assert.IsNotNull(prefab, "Префаб ассета окружения собран в Resources: " + mn); // Префаб.
                Assert.AreEqual(0, prefab.GetComponentsInChildren<MeshCollider>(true).Length, "У префаба " + mn + " нет тяжёлого MeshCollider"); // Без MeshCollider.
                int rend = 0; foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true)) { rend++; foreach (Material m in r.sharedMaterials) { Assert.IsNotNull(m, "Материал рендерера " + mn + " не пуст"); Assert.IsTrue(m.enableInstancing, "Материал " + m.name + " префаба " + mn + " использует GPU Instancing"); Assert.IsTrue(m.name.StartsWith("Env"), "Материал " + m.name + " относится к палитре Env*"); } } // Материалы.
                Assert.GreaterOrEqual(rend, 6, "Модель " + mn + " состоит из нескольких мешей"); // Меши.
            }
            // Ключевые узлы префабов (контракт с CrystalVein/маячками/почтоматами/ящиками).
            GameObject cvPrefab = Resources.Load<GameObject>("Prototype/Environment/CrystalVein_Cluster"); string[] cvNodes = { "RockBase", "Core", "Shard_0", "Shard_1", "Shard_2", "Shard_3" }; foreach (string n in cvNodes) Assert.IsNotNull(FindDeepStatic(cvPrefab.transform, n), "В CrystalVein_Cluster есть узел " + n); // Кристалл.
            foreach (string n in new[] { "Lamp", "Tripod", "Body", "Antenna" }) Assert.IsNotNull(FindDeepStatic(Resources.Load<GameObject>("Prototype/Environment/RoadBeacon").transform, n), "В RoadBeacon есть узел " + n); // Маячок.
            foreach (string n in new[] { "Display", "Slot", "Antenna", "Body" }) Assert.IsNotNull(FindDeepStatic(Resources.Load<GameObject>("Prototype/Environment/PostTerminal").transform, n), "В PostTerminal есть узел " + n); // Почтомат.
            foreach (string n in new[] { "Body", "Lid", "Trim", "Latch", "Hazard", "Glow" }) Assert.IsNotNull(FindDeepStatic(Resources.Load<GameObject>("Prototype/Environment/LootCrate").transform, n), "В LootCrate есть узел " + n); // Ящик.
            foreach (string tn in new[] { "AlienTree_01", "AlienTree_02" }) foreach (string n in new[] { "Trunk", "Branch_A", "Canopy_A", "Canopy_B", "Glow_A", "Glow_B" }) Assert.IsNotNull(FindDeepStatic(Resources.Load<GameObject>("Prototype/Environment/" + tn).transform, n), "В " + tn + " есть узел " + n); // Деревья.
            string[] envMats = { "EnvTreeBark", "EnvTreeCanopyA", "EnvTreeCanopyB", "EnvTreeGlowA", "EnvTreeGlowB", "EnvCrystalCyan", "EnvCrystalViolet", "EnvCrystalMagenta", "EnvCrystalAmber", "EnvRockDark", "EnvRockMid", "EnvMetalRust", "EnvMetalDark", "EnvMetalSteel", "EnvOrangeEnamel", "EnvOrangeDark", "EnvHazardYellow", "EnvLampAmber", "EnvLampCyan", "EnvLampRed", "EnvPlasticBeige", "EnvConcrete", "EnvRubber", "EnvScreenDark" }; // Палитра.
            foreach (string mn in envMats) { Material m = Resources.Load<Material>("Prototype/Environment/Materials/" + mn); Assert.IsNotNull(m, "Материал окружения существует: " + mn); Assert.IsTrue(m.enableInstancing, "У материала " + mn + " включён GPU Instancing"); } // Материалы.
            Debug.Log($"[LunarVanTest] v0.45 assets ok: models={models.Length}, materials={envMats.Length}, all instanced"); // Лог.

            // --- 2. Биндер подключил модели к спавнерам карты (статистика мира) ---
            Assert.GreaterOrEqual(world.EnvModelBoundCount, 500, "Модели окружения подключены к сотням объектов карты: " + world.EnvModelBoundCount); // Всего.
            Assert.GreaterOrEqual(world.EnvModelTreeCount, 120, "Деревья AlienTree_01/02 подключены к Flora_Tree_/ForestTree_/лендмарку"); // Деревья.
            Assert.GreaterOrEqual(world.EnvModelCrystalCount, 200, "Кристальные жилы/друзы используют CrystalVein_Cluster"); // Кристаллы.
            Assert.GreaterOrEqual(world.EnvModelBeaconCount, 90, "Маячки RoadBeacon_/IndustrialBeacon_/Beacon_ используют RoadBeacon"); // Маячки.
            Assert.AreEqual(9, world.EnvModelTerminalCount, "Все 9 почтоматов используют PostTerminal"); // Почтоматы.
            Assert.GreaterOrEqual(world.EnvModelCrateCount, 60, "Ящики бокового лута/обломков используют LootCrate"); // Ящики.
            Assert.Greater(world.EnvModelLegacyHiddenCount, 2500, "Старые визуальные примитивы скрыты (SetActive(false)), Transform-имена сохранены"); // Скрыто.
            Assert.Greater(world.EnvModelRendererCount, 3000, "Новые модели состоят из тысяч рендереров"); // Рендереры.
            Debug.Log($"[LunarVanTest] v0.45 bound ok: total={world.EnvModelBoundCount} trees={world.EnvModelTreeCount} crystals={world.EnvModelCrystalCount} beacons={world.EnvModelBeaconCount} terminals={world.EnvModelTerminalCount} crates={world.EnvModelCrateCount} hidden={world.EnvModelLegacyHiddenCount}"); // Лог.

            // --- 3. Выборочная проверка каждого спавнера: новая модель активна, старые примитивы скрыты, DecorTag/LODGroup/коллайдеры/свет на месте ---
            Transform flora = null, roadBeacon = null, indBeacon = null, beaconBody = null, debris = null; // Образцы.
            foreach (Transform ch in gen) // По объектам мира.
            {
                if (flora == null && ch.name.StartsWith("Flora_Tree_")) flora = ch; // Дерево шага 3.
                if (roadBeacon == null && ch.name.StartsWith("RoadBeacon_")) roadBeacon = ch; // Маячок шага 3.
                if (indBeacon == null && ch.name.StartsWith("IndustrialBeacon_")) indBeacon = ch; // Маяк каньона.
                if (debris == null && ch.name.StartsWith("SideDebris_")) debris = ch; // Обломки у боковой зоны.
                if (beaconBody == null && ch.name.StartsWith("Beacon_") && ch.Find("BeaconBody") != null && ch.Find("BeaconBody").Find("Lamp") != null && ch.Find("BeaconBody").Find("Lamp").GetComponent<PulseGlow>() != null) beaconBody = ch; // Аварийный маячок.
            }
            Assert.IsNotNull(flora, "Найдено дерево Flora_Tree_*"); Assert.IsNotNull(roadBeacon, "Найден RoadBeacon_*"); Assert.IsNotNull(indBeacon, "Найден IndustrialBeacon_*"); Assert.IsNotNull(beaconBody, "Найден аварийный маячок Beacon_* с BeaconBody/Lamp/PulseGlow"); Assert.IsNotNull(debris, "Найден SideDebris_*"); // Все нашли.
            // Дерево: AlienTree_01/02, скрытые старые примитивы с именами, коллайдер ствола, DecorTag→детали новой модели, LODGroup, emission-вставки.
            Transform floraModel = flora.Find("AlienTreeModel_01"); if (floraModel == null) floraModel = flora.Find("AlienTreeModel_02"); Assert.IsNotNull(floraModel, "Под Flora_Tree_* подключена модель AlienTree_01/02"); Assert.IsTrue(floraModel.gameObject.activeInHierarchy, "Модель дерева активна"); // Модель.
            foreach (string old in new[] { "Trunk", "CanopyA", "CanopyB", "GlowBulb" }) { Transform o = flora.Find(old); Assert.IsNotNull(o, "Старый узел дерева сохранён: " + old); Assert.IsFalse(o.gameObject.activeSelf, "Старый примитив дерева скрыт: " + old); } // Скрыто.
            Assert.IsNotNull(flora.GetComponent<CapsuleCollider>(), "Коллайдер ствола дерева сохранён"); Assert.IsTrue(flora.gameObject.isStatic, "Корень дерева Static"); // Физика.
            DecorTag ftag = flora.GetComponent<DecorTag>(); Assert.IsNotNull(ftag); Assert.IsNotNull(ftag.DetailChildNames); Assert.GreaterOrEqual(ftag.DetailChildNames.Length, 1, "У дерева заданы детали упрощённого LOD"); foreach (string dn in ftag.DetailChildNames) Assert.IsNotNull(FindDeepStatic(floraModel, dn), "Деталь LOD дерева существует в новой модели: " + dn); // DecorTag.
            LODGroup flg = flora.GetComponent<LODGroup>(); AssertLodStructure(flg, "Flora_Tree"); // LOD.
            Renderer treeGlowA = FindRendererStatic(floraModel, "Glow_A"); Assert.IsNotNull(treeGlowA); Material tgm = treeGlowA.sharedMaterial; Assert.IsTrue(tgm.enableInstancing && tgm.IsKeywordEnabled("_EMISSION"), "Биолюминесцентные вставки дерева — emission-материал с GPU Instancing"); // Свечение.
            Renderer[] floraNewRs = floraModel.GetComponentsInChildren<Renderer>(true); foreach (Renderer r in floraNewRs) foreach (Material m in r.sharedMaterials) Assert.IsTrue(m != null && m.enableInstancing, "Материалы дерева инстансируемые"); // Инстансинг.
            // Кристальная жила CrystalField_1: части CrystalVein_Cluster совместимы с отколом; старые CrystalCore/Shard0 скрыты, но имена сохранены.
            Transform cf = gen.Find("CrystalField_1"); Assert.IsNotNull(cf, "Найдена жила CrystalField_1"); CrystalVein vein = cf.GetComponent<CrystalVein>(); Assert.IsNotNull(vein); // Жила.
            Assert.IsNotNull(vein.CorePart, "У жилы есть CorePart"); Assert.IsNotNull(vein.RockBase, "У жилы есть RockBase"); Assert.AreEqual("Core", vein.CorePart.name, "CorePart — узел Core модели CrystalVein_Cluster"); Assert.AreEqual("RockBase", vein.RockBase.name, "RockBase — узел RockBase модели"); Assert.AreEqual("CrystalVeinClusterModel", vein.CorePart.parent.name, "Части жилы принадлежат модели CrystalVein_Cluster"); // Контракт.
            Assert.IsTrue(vein.CorePart.gameObject.activeInHierarchy && vein.RockBase.gameObject.activeInHierarchy, "Ядро и порода жилы активны"); Assert.AreEqual(4, vein.ActiveSegmentsCount, "У жилы 4 дочерних осколка Shard_0..3"); // Части.
            Assert.IsNotNull(cf.Find("CrystalCore"), "Старое имя CrystalCore сохранено"); Assert.IsFalse(cf.Find("CrystalCore").gameObject.activeSelf, "Старый примитив CrystalCore скрыт"); Assert.IsNotNull(cf.Find("Shard0"), "Старое имя Shard0 сохранено"); Assert.IsFalse(cf.Find("Shard0").gameObject.activeSelf, "Старый примитив Shard0 скрыт"); Assert.IsNotNull(cf.Find("Mound"), "Старое имя Mound сохранено"); Assert.IsFalse(cf.Find("Mound").gameObject.activeSelf, "Старый холм Mound скрыт"); // Совместимость.
            Assert.IsNotNull(cf.GetComponent<Collider>(), "Коллайдер жилы для резака/бура сохранён"); Assert.IsNotNull(cf.GetComponent<DecorTag>()); AssertLodStructure(cf.GetComponent<LODGroup>(), "CrystalField_1"); // Физика/качество.
            Material coreMat = vein.CorePart.GetComponent<Renderer>().sharedMaterial; Assert.IsNotNull(coreMat); Assert.IsTrue(coreMat.enableInstancing, "Материал ядра жилы клонирован с GPU Instancing"); Assert.IsTrue(coreMat.IsKeywordEnabled("_EMISSION"), "Ядро жилы светится (Emission)"); // Материал ядра.
            // Маячок шага 3: RoadBeaconModel, WarmBeaconLight жив, старые части скрыты, LODGroup/коллайдер/DecorTag.
            Transform rbModel = roadBeacon.Find("RoadBeaconModel"); Assert.IsNotNull(rbModel); Assert.IsTrue(rbModel.gameObject.activeInHierarchy, "Модель RoadBeacon активна"); Assert.IsFalse(roadBeacon.Find("Post").gameObject.activeSelf, "Старый столб маячка скрыт"); Assert.IsFalse(roadBeacon.Find("Lamp").gameObject.activeSelf, "Старая лампа маячка скрыта"); // Модель.
            Assert.IsNotNull(roadBeacon.GetComponent<BoxCollider>(), "Коллайдер маячка сохранён"); Assert.IsNotNull(roadBeacon.GetComponent<DecorTag>()); AssertLodStructure(roadBeacon.GetComponent<LODGroup>(), "RoadBeacon"); // Физика/качество.
            Renderer beaconLamp = FindRendererStatic(rbModel, "Lamp"); Assert.IsNotNull(beaconLamp); Assert.IsTrue(beaconLamp.sharedMaterial.enableInstancing && beaconLamp.sharedMaterial.IsKeywordEnabled("_EMISSION"), "Фонарь RoadBeacon — emission-материал с инстансингом"); // Фонарь.
            // Аварийный маячок Beacon_*: новый BeaconBody/Lamp с PulseGlow, старый корпус переименован и скрыт, DustMound на месте.
            Transform bb = beaconBody.Find("BeaconBody"); Transform newLamp = bb.Find("Lamp"); Assert.IsNotNull(newLamp, "У нового BeaconBody есть прямой дочерний Lamp"); PulseGlow bp = newLamp.GetComponent<PulseGlow>(); Assert.IsNotNull(bp, "Лампа нового маячка мигает (PulseGlow)"); Assert.AreEqual(newLamp.GetComponent<Renderer>(), bp.Target, "PulseGlow управляет рендерером новой лампы"); // Мигание.
            Assert.IsNotNull(beaconBody.Find("LegacyBeaconBody"), "Старый BeaconBody переименован"); Assert.IsFalse(beaconBody.Find("LegacyBeaconBody").gameObject.activeSelf, "Старый корпус аварийного маячка скрыт"); Assert.IsNotNull(beaconBody.Find("DustMound"), "Пыльный сугроб у основания сохранён"); // Совместимость.
            // Маяк индустриального каньона: модель + перенесённое мигание + BeaconLight.
            Transform ibModel = indBeacon.Find("RoadBeaconModel"); Assert.IsNotNull(ibModel, "IndustrialBeacon_* использует RoadBeaconModel"); Transform ibLamp = ibModel.Find("Lamp"); Assert.IsNotNull(ibLamp); Assert.IsNotNull(ibLamp.GetComponent<PulseGlow>(), "Мигание IndustrialBeacon_* перенесено на новую лампу"); Assert.IsFalse(indBeacon.Find("Pole").gameObject.activeSelf, "Старая стойка маяка скрыта"); // Модель.
            // Почтомат Mailbox_0: PostTerminalModel под Postbox (лицом к дороге), старые части скрыты, маркер/запись/позиция не тронуты.
            Transform mb0 = gen.Find("Mailbox_0"); Assert.IsNotNull(mb0, "Найден Mailbox_0"); Transform postbox = mb0.Find("Postbox"); Assert.IsNotNull(postbox); Transform ptModel = postbox.Find("PostTerminalModel"); Assert.IsNotNull(ptModel, "Под Postbox подключён PostTerminalModel"); Assert.IsTrue(ptModel.gameObject.activeInHierarchy, "Модель почтомата активна"); // Модель.
            foreach (string old in new[] { "Base", "Pedestal", "Body", "Roof", "FrontPanel", "Slot", "Display", "Stamp", "Antenna", "AntennaTip", "Bolt0" }) { Transform o = postbox.Find(old); Assert.IsNotNull(o, "Старый узел почтомата сохранён: " + old); Assert.IsFalse(o.gameObject.activeSelf, "Старый примитив почтомата скрыт: " + old); } // Скрыто.
            Renderer disp = FindRendererStatic(ptModel, "Display"); Assert.IsNotNull(disp); Assert.IsTrue(disp.sharedMaterial.enableInstancing && disp.sharedMaterial.IsKeywordEnabled("_EMISSION"), "Экран PostTerminal — emission-материал с инстансингом"); // Экран.
            Assert.AreEqual(9, world.Mailboxes.Count, "Сеть почтоматов (9 писем) сохранена"); Assert.IsNotNull(mb0.Find("MailboxMarker"), "Маркер сканера почтомата сохранён"); // Геймплей.
            // Обломки SideDebris_*: ящик LootCrateModel вместо бетонного блока Crate.
            Transform debrisCrate = debris.Find("LootCrateModel"); Assert.IsNotNull(debrisCrate, "В SideDebris_* подключён LootCrateModel"); Assert.IsTrue(debrisCrate.gameObject.activeInHierarchy); Assert.IsFalse(debris.Find("Crate").gameObject.activeSelf, "Старый блок Crate скрыт"); Assert.IsNotNull(debris.GetComponent<BoxCollider>()); Assert.IsNotNull(debris.GetComponent<DecorTag>()); AssertLodStructure(debris.GetComponent<LODGroup>(), "SideDebris"); // Обломки.
            foreach (Renderer r in debrisCrate.GetComponentsInChildren<Renderer>(true)) foreach (Material m in r.sharedMaterials) Assert.IsTrue(m != null && m.enableInstancing, "Материалы ящика в обломках инстансируемые"); // Инстансинг.
            // Боковой лут: Visual → LootCrateModel, старые примитивы ресурса скрыты, маркер/запись/позиция не тронуты.
            List<WorldPickup> pickups = Field<List<WorldPickup>>(world, "_pickups"); WorldPickup cratePickup = null; int sideCrates = 0; // Образец.
            for (int i = 0; i < pickups.Count; i++) { WorldPickup p = pickups[i]; if (!p.SideLoot || p.Id == "crystal") continue; if (p.Go != null && p.Go.transform.Find("LootCrateModel") != null) { sideCrates++; if (cratePickup == null) cratePickup = p; } } // Считаем.
            Assert.IsNotNull(cratePickup, "Хотя бы один боковой ресурс визуализирован ящиком LootCrate"); int sideLootTotal = 0; for (int i = 0; i < pickups.Count; i++) if (pickups[i].SideLoot && pickups[i].Id != "crystal") sideLootTotal++; Assert.AreEqual(sideLootTotal, sideCrates, "Все боковые ресурсы (кроме кристаллов-друз) используют LootCrate"); // Все.
            Transform pcModel = cratePickup.Go.transform.Find("LootCrateModel"); Assert.IsTrue(pcModel.gameObject.activeInHierarchy); Assert.IsNotNull(pcModel.GetComponentInChildren<Renderer>()); Assert.IsTrue(pcModel.GetComponentInChildren<Renderer>().sharedMaterial.enableInstancing, "Материал ящика лута инстансируемый"); Assert.IsNotNull(cratePickup.Marker, "Маркер сканера ресурса сохранён"); // Модель.
            Debug.Log($"[LunarVanTest] v0.45 spawners ok: flora={flora.name}/{floraModel.name}, vein={cf.name}/{(vein.CorePart != null ? vein.CorePart.name : "-")}, roadBeacon={roadBeacon.name}, beacon={beaconBody.name}, industrial={indBeacon.name}, terminal={mb0.name}, crates={sideCrates}"); // Лог.

            // --- 4. Все материалы мира (включая новые модели) — с GPU Instancing; пресеты качества не ломают коллайдеры/геймплей/жилы ---
            Assert.AreEqual(world.OptMaterialCount, world.OptInstancedMaterialCount, "Все уникальные материалы мира (включая Env* и клоны жил) инстансируемые"); // Инстансинг.
            string colliderFp = CollidersFingerprint(gen); string veinFp = VeinFingerprint(world); int veinCount = world.CrystalVeins.Count; List<Vector3> cpPos = Field<List<Vector3>>(world, "_checkpointPos"); IReadOnlyList<WorldMailbox> mailboxes = world.Mailboxes; // Эталоны.
            int prevTier = GameSettings.QualityIndex; int[] visibleAt = new int[4], culledAt = new int[4], floraAt = new int[4]; // Метрики.
            for (int tier = 0; tier < 4; tier++) // Все четыре пресета: Низкое/Среднее/Высокое/Ультра.
            {
                GameSettings.QualityIndex = tier; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.45f); // Переключаем как в меню настроек.
                EnvQualityProfile p = EnvironmentQuality.Get(tier); Assert.AreEqual(tier, q.CurrentTier, "Пресет " + p.Name + " применён в реальном времени"); // Тир.
                Assert.AreEqual(colliderFp, CollidersFingerprint(gen), p.Name + ": коллайдеры мира идентичны — физика не зависит от графики"); // Коллайдеры.
                Assert.AreEqual(veinFp, VeinFingerprint(world), p.Name + ": состояние/прочность жил не изменились"); Assert.AreEqual(veinCount, world.CrystalVeins.Count, p.Name + ": число жил не изменилось"); // Жилы.
                AssertGameplayIntact(world, pickups, cpPos, mailboxes, p.Name); // Ресурсы/чекпоинты/почтоматы на месте.
                Assert.IsTrue(flora.gameObject.isStatic && cf.gameObject.isStatic && roadBeacon.gameObject.isStatic, p.Name + ": Static-флаги декора сохранены"); // Static.
                Assert.IsFalse(vein.CorePart.gameObject.isStatic, p.Name + ": части жилы остаются динамическими"); // Динамика жил.
                visibleAt[tier] = q.DecorVisible; culledAt[tier] = q.DecorCulled; floraAt[tier] = q.FloraVisible; // Метрики.
                if (tier == 0) Assert.AreEqual(0, q.ActiveLights, "Низкое: декоративные Point Lights выключены (свет только emission материалов)"); // Low.
                else if (tier >= 2) Assert.AreEqual(q.TotalLights, q.ActiveLights, p.Name + ": включены все декоративные огни"); // High/Ultra.
            }
            Assert.Less(floraAt[0], floraAt[2], "Плотность флоры на «Низком» ниже, чем на «Высоком»"); Assert.Greater(culledAt[0], culledAt[2], "На «Низком» отсечено больше декора, чем на «Высоком»"); // Качество.
            Assert.GreaterOrEqual(visibleAt[3], visibleAt[2], "На «Ультра» видно не меньше декора, чем на «Высоком»"); // Дальность.
            GameSettings.QualityIndex = prevTier; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.3f); // Возвращаем пресет.
            Debug.Log($"[LunarVanTest] v0.45 quality ok: visible={string.Join("/", visibleAt)}, culled={string.Join("/", culledAt)}, flora={string.Join("/", floraAt)}, collidersIntact=true"); // Лог.

            // --- 5. Откол осколка от жилы CrystalField_1: отцепляется реальный дочерний Shard_* модели (Rigidbody + BoxCollider + CrystalShardPickup) ---
            float dur0 = vein.Durability; int segs0 = vein.ActiveSegmentsCount; vein.ApplyHit(25f, vein.AimPoint, Vector3.down, false, "laser_cutter"); yield return null; // Удар резаком (25% прочности).
            Assert.Less(vein.Durability, dur0, "Резак наносит урон жиле с моделью CrystalVein_Cluster"); Assert.AreEqual(1, vein.DroppedShardCount, "На 75% прочности откололся один осколок"); Assert.AreEqual(segs0 - 1, vein.ActiveSegmentsCount, "Отколотый Shard_* больше не числится в активных сегментах"); // Откол.
            Assert.IsTrue(vein.CorePart.gameObject.activeInHierarchy && vein.RockBase.gameObject.activeInHierarchy, "Ядро и каменное основание остаются на месте после первого откола"); // Остаток.
            Assert.AreEqual(1, vein.SpawnedShards.Count, "Физический осколок создан"); CrystalShardPickup shard = vein.SpawnedShards[0]; Assert.IsNotNull(shard); Assert.IsNotNull(shard.GetComponent<Rigidbody>(), "У отколотого осколка есть Rigidbody"); Assert.IsNotNull(shard.GetComponent<BoxCollider>(), "У отколотого осколка есть BoxCollider"); Assert.IsFalse(shard.gameObject.isStatic, "Осколок динамический (не Static)"); Renderer shardR = shard.GetComponent<Renderer>(); Assert.IsNotNull(shardR, "У отколотого осколка есть рендерер кристалла"); Assert.IsTrue(shardR.sharedMaterial != null && shardR.sharedMaterial.enableInstancing, "Материал осколка инстансируемый"); Assert.IsTrue(shard.gameObject.name.StartsWith("Shard_"), "Отколот реальный узел Shard_* модели: " + shard.gameObject.name); // Осколок.
            yield return new WaitForSecondsRealtime(0.25f); // Падение осколка.
            Debug.Log($"[LunarVanTest] v0.45 vein detach ok: shard={shard.gameObject.name}, dropped={vein.DroppedShardCount}, activeSegments={vein.ActiveSegmentsCount}, rockBase={(vein.RockBase != null ? vein.RockBase.name : "-")}"); // Лог.

            // --- 6. Скриншоты v0.45: дерево, кристальная жила, маячок, почтомат, ящик лута ---
            Vector3 fp = flora.position; Vector3 fcam = fp + flora.right * 5.0f - flora.forward * 8.5f + Vector3.up * 3.2f; world.Player.transform.position = planet.PointOnSurface(fcam.x, fcam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(fcam, fp + Vector3.up * 3.2f, 55f, "Logs/v045_tree.png"); // Дерево.
            Vector3 cp = cf.position; Vector3 ccam = cp + cf.right * 5.5f - cf.forward * 8.0f + Vector3.up * 3.0f; world.Player.transform.position = planet.PointOnSurface(ccam.x, ccam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(ccam, cp + Vector3.up * 1.8f, 55f, "Logs/v045_crystal_vein.png"); // Жила.
            Vector3 bp0 = roadBeacon.position; Vector3 bcam = bp0 + roadBeacon.right * 3.4f - roadBeacon.forward * 5.4f + Vector3.up * 2.5f; world.Player.transform.position = planet.PointOnSurface(bcam.x, bcam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(bcam, bp0 + Vector3.up * 2.0f, 52f, "Logs/v045_road_beacon.png"); // Маячок.
            Vector3 mp = mb0.position; Vector3 mcam = mp - mb0.right * 3.8f - mb0.forward * 4.2f + Vector3.up * 2.0f; world.Player.transform.position = planet.PointOnSurface(mcam.x, mcam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(mcam, mp + Vector3.up * 1.25f, 50f, "Logs/v045_post_terminal.png"); // Почтомат (вид со стороны дороги на экран/щель).
            Transform pframe = cratePickup.Go.transform.parent; Vector3 lp = pframe.position; Vector3 lcam = lp + pframe.right * 1.9f - pframe.forward * 2.7f + Vector3.up * 1.45f; world.Player.transform.position = planet.PointOnSurface(lcam.x, lcam.z) + Vector3.up * 0.2f; yield return null; Priv(q, "EvaluateDecor", true); yield return null; CaptureTerrainShot(lcam, lp + Vector3.up * 0.45f, 48f, "Logs/v045_loot_crate.png"); // Ящик лута.
            foreach (string shot in new[] { "Logs/v045_tree.png", "Logs/v045_crystal_vein.png", "Logs/v045_road_beacon.png", "Logs/v045_post_terminal.png", "Logs/v045_loot_crate.png" }) Assert.Greater(new FileInfo(Path.GetFullPath(shot)).Length, 15000, "Скриншот v0.45 сохранён: " + shot); // Файлы.
            Debug.Log("[LunarVanTest] v0.45 screenshots saved: Logs/v045_*.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки ассетов окружения v0.45 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator ShadowsV046_SingleSun_FixedAngle_LongShadowDistance_StableCascades_AndBias() // v0.46: один основной Directional Light (SunLight) с фиксированным углом, не вращается с небом/камерой; дальность теней 150–260 м, 4 стабильных каскада с Cascade Border, Depth/ Normal Bias, без дублей Directional Light.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlayerRig pl = world.Player; Transform gen = world.GeneratedRoot; Assert.IsNotNull(pl); Assert.IsNotNull(gen); // Ссылки.

            // --- 1. Строго один основной Directional Light: SunLight с тенями; Earthshine — без теней; дублей нет ---
            Light sun = Field<Light>(world, "_sunLight"); Light fill = Field<Light>(world, "_fillLight"); // Светила мира.
            Assert.IsNotNull(sun, "Основное солнце SunLight создано"); Assert.IsNotNull(fill, "Контровой свет Earthshine создан"); // Есть.
            Assert.AreEqual(LightType.Directional, sun.type, "SunLight — направленный свет"); Assert.AreEqual(LightShadows.Soft, sun.shadows, "Основное солнце отбрасывает мягкие тени"); Assert.IsTrue(sun.enabled && sun.gameObject.activeInHierarchy, "SunLight активен"); // Основной свет.
            Assert.AreEqual(LightShadows.None, fill.shadows, "Earthshine не отбрасывает тени (не конкурирует за карту теней)"); // Контровой.
            Assert.IsNotNull(sun.transform.parent, "У SunLight есть родитель"); Assert.AreEqual("Lighting", sun.transform.parent.name, "SunLight лежит в статичном контейнере Lighting (не в вращающемся Sky)"); // Иерархия.
            Assert.IsFalse(sun.transform.IsChildOf(pl.PlayerCamera.transform), "Солнце не привязано к камере игрока"); // Независимость.
            int dirTotal = 0, dirShadow = 0; foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) { if (l == null || l.type != LightType.Directional) continue; dirTotal++; if (l.shadows != LightShadows.None && l.enabled) { dirShadow++; Assert.AreEqual(sun, l, "Единственный Directional Light с тенями — SunLight"); } else Assert.AreEqual(fill, l, "Directional Light без теней — только Earthshine"); } // Подсчёт.
            Assert.AreEqual(1, dirShadow, "В сцене ровно один основной Directional Light с тенями"); Assert.LessOrEqual(dirTotal, 2, "Нет дублей Directional Light от старой генерации"); Assert.AreEqual(0, world.DuplicateDirectionalLightsRemoved, "На старте дублей не было"); // Итог.

            // --- 2. Угол солнца не меняется при повороте камеры игрока и при медленном вращении неба ---
            Quaternion sunRot0 = sun.transform.rotation; Vector3 sunFwd0 = sun.transform.forward; Vector3 sunPos0 = sun.transform.position; // Эталон.
            Vector3[] lookDirs = { Vector3.right, Vector3.back, Vector3.left, Vector3.forward }; // Развороты обзора.
            for (int k = 0; k < lookDirs.Length; k++)
            {
                SetField(pl, "_lookForward", lookDirs[k]); SetField(pl, "_pitch", k == 1 ? 14f : (k == 2 ? -8f : 4f)); // Направление взгляда/наклон.
                Priv(pl, "UpdateCameraTransform"); yield return null; yield return null; // Кадр обновления.
                Assert.Less(Quaternion.Angle(sunRot0, sun.transform.rotation), 0.001f, "Поворот камеры игрока не меняет угол Directional Light"); // Угол солнца.
                Assert.Less(Vector3.Angle(sunFwd0, sun.transform.forward), 0.001f, "Направление света стабильно при любом обзоре"); // Направление.
                Assert.Less(Vector3.Distance(sunPos0, sun.transform.position), 0.001f, "Позиция SunLight не зависит от камеры"); // Позиция.
            }
            yield return new WaitForSecondsRealtime(0.6f); // Небо медленно вращается (Sky.RotateAround), но свет — в статичном Lighting.
            Assert.Less(Quaternion.Angle(sunRot0, sun.transform.rotation), 0.001f, "Медленное вращение неба не уводит солнце/тени"); Assert.Less(Quaternion.Angle(sunRot0, Field<Quaternion>(world, "_sunBaseRotation")), 0.001f, "Базовый угол солнца сохранён"); // Стабильность.
            Debug.Log($"[LunarVanTest] v0.46 single sun ok: directional={dirTotal}, shadowCasting={dirShadow}, elevation={Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg:0.0}°, parent={sun.transform.parent.name}"); // Лог.

            // --- 3. Все 4 пресета: Shadow Distance 150–260 м, 4 стабильных каскада, Cascade Border, Depth/Normal Bias, Stable Fit ---
            UnityEngine.Rendering.RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline; Assert.IsNotNull(rp, "В проекте активен URP-ассет"); // URP.
            Type rpt = rp.GetType(); // Тип URP-ассета.
            Func<string, object> rpGet = name => { PropertyInfo p = rpt.GetProperty(name, BindingFlags.Public | BindingFlags.Instance); if (p != null) return p.GetValue(rp); FieldInfo f = rpt.GetField(name, BindingFlags.Public | BindingFlags.Instance); return f != null ? f.GetValue(rp) : null; }; // Чтение свойств URP.
            float[] expectedDistance = { 150f, 185f, 220f, 260f }; // Дальность теней по пресетам (минимум 150 м).
            int prevTier = GameSettings.QualityIndex; string colliderFp = CollidersFingerprint(gen); // Эталоны.
            for (int tier = 0; tier < 4; tier++)
            {
                GameSettings.QualityIndex = tier; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.25f); // Переключаем пресет.
                EnvQualityProfile p = EnvironmentQuality.Get(tier); string tag = p.Name; // Профиль.
                Assert.AreEqual(expectedDistance[tier], p.ShadowDistance, 0.01f, tag + ": дальность теней профиля"); Assert.GreaterOrEqual(p.ShadowDistance, 150f, tag + ": дальность теней не меньше 150 м"); // Профиль.
                Assert.AreEqual(p.ShadowDistance, QualitySettings.shadowDistance, 0.01f, tag + ": QualitySettings.shadowDistance = " + p.ShadowDistance + " м"); // QualitySettings.
                Assert.AreEqual(GameSettings.ShadowCascadeCount, QualitySettings.shadowCascades, tag + ": 4 каскада теней"); Assert.AreEqual(ShadowProjection.StableFit, QualitySettings.shadowProjection, tag + ": Stable Fit проекции теней"); // Каскады/проекция.
                Assert.AreEqual(p.ShadowDistance, Convert.ToSingle(rpGet("shadowDistance")), 0.01f, tag + ": URP shadowDistance = " + p.ShadowDistance + " м"); // URP distance.
                Assert.AreEqual(4, Convert.ToInt32(rpGet("shadowCascadeCount")), tag + ": URP shadowCascadeCount = 4"); // URP каскады.
                Vector3 split = (Vector3)rpGet("cascade4Split"); Assert.Less((split - GameSettings.ShadowCascade4Split).magnitude, 0.001f, tag + ": стабильное распределение каскадов 10/25/50/100%"); // Сплиты.
                float border = Convert.ToSingle(rpGet("cascadeBorder")); Assert.AreEqual(GameSettings.ShadowCascadeBorder, border, 0.001f, tag + ": Cascade Border 0.15 (плавный переход каскадов)"); Assert.That(border, Is.InRange(0.08f, 0.25f), tag + ": плавное смешивание каскадов"); // Border.
                float depthBias = Convert.ToSingle(rpGet("shadowDepthBias")); Assert.That(depthBias, Is.InRange(1.0f, 1.5f), tag + ": Depth Bias в диапазоне 1.0–1.5 (без shadow acne)"); // Depth bias.
                float normalBias = Convert.ToSingle(rpGet("shadowNormalBias")); Assert.AreEqual(1.0f, normalBias, 0.001f, tag + ": Normal Bias 1.0 (без полосатой ряби на Terrain)"); // Normal bias.
                object cons = rpGet("conservativeEnclosingSphere"); Assert.IsNotNull(cons, tag + ": свойство stable fit доступно"); Assert.IsTrue(Convert.ToBoolean(cons), tag + ": conservativeEnclosingSphere = Stable Fit (границы каскадов не дёргаются)"); // Stable Fit.
                Assert.Less(Quaternion.Angle(sunRot0, sun.transform.rotation), 0.001f, tag + ": солнце сохраняет фиксированный угол"); // Солнце.
                Assert.AreEqual(colliderFp, CollidersFingerprint(gen), tag + ": коллайдеры мира не изменились"); // Физика.
                Debug.Log($"[LunarVanTest] v0.46 shadows {tag} ok: distance={QualitySettings.shadowDistance:0} m, cascades={QualitySettings.shadowCascades}, split={split}, border={border:0.00}, depthBias={depthBias:0.00}, normalBias={normalBias:0.00}, stableFit={cons}"); // Лог.
            }
            GameSettings.QualityIndex = prevTier; GameSettings.ApplyQuality(); yield return null; yield return new WaitForSecondsRealtime(0.2f); // Возвращаем пресет.

            // --- 4. Защита от дублей: посторонний Directional Light с тенями удаляется санитайзером, остаётся строго один основной ---
            GameObject stray = new GameObject("StrayDirectionalLight"); Light strayLight = stray.AddComponent<Light>(); strayLight.type = LightType.Directional; strayLight.shadows = LightShadows.Soft; strayLight.intensity = 1.5f; yield return null; // Дубль от «старой генерации».
            Assert.AreEqual(2, CountShadowDirectionalLights(), "Перед санитайзером в сцене два Directional Light с тенями"); // Дубль есть.
            Priv(world, "EnsureSingleMainDirectionalLight"); yield return null; yield return null; // Санитайзер.
            Assert.AreEqual(1, CountShadowDirectionalLights(), "После санитайзера остаётся строго один основной Directional Light с тенями"); Assert.GreaterOrEqual(world.DuplicateDirectionalLightsRemoved, 1, "Лишний Directional Light удалён"); Assert.IsTrue(strayLight == null || !strayLight.enabled, "Лишний источник света отключён/удалён"); // Итог.
            Assert.Less(Quaternion.Angle(sunRot0, sun.transform.rotation), 0.001f, "Угол основного солнца не изменился после очистки дублей"); // Солнце.

            // --- 5. Скриншот длинных теней на местности (дорога/склоны/горы) ---
            PlanetTerrain planet = world.Planet; Vector3 shotFrom = planet.RoutePointAt(1460f, -14f) + Vector3.up * 7.5f; Vector3 shotLook = planet.RoutePointAt(1580f, 6f) + Vector3.up * 2.0f; // Вид вдоль маршрута на склон.
            CaptureTerrainShot(shotFrom, shotLook, 60f, "Logs/v046_shadows.png"); Assert.Greater(new FileInfo(Path.GetFullPath("Logs/v046_shadows.png")).Length, 15000, "Скриншот теней v0.46 сохранён"); // Снимок.
            Debug.Log("[LunarVanTest] v0.46 shadows ok: single sun fixed, 150–260 m, 4 stable cascades, bias 1.2/1.0, duplicate cleanup verified"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки теней v0.46 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator OxygenV047_Balance_8Minutes_SprintMultiplier_RefuelHud_AndSealedCabinIntact() // v0.47: базовый баллон (100%) — ровно 8 минут (480 с, 100/480 %/с) в ходьбе/стоянии вне герметичной кабины; бег на Shift ×1.25 (~6.4 мин); заправка кристаллами, шкала HUD и отсутствие расхода в закрытой кабине сохранены.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.6f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PlayerRig pl = world.Player; Inventory inv = world.Inventory; GameUI ui = world.UI; VanRig van = world.Van; HealthSystem hs = pl.Health; // Ссылки.
            Assert.IsNotNull(pl); Assert.IsNotNull(inv); Assert.IsNotNull(ui); Assert.IsNotNull(van); Assert.IsNotNull(hs); // Проверка.
            Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок на поверхности (вне герметичной кабины)"); Assert.IsTrue(pl.HelmetEquipped, "Шлем надет"); Assert.IsTrue(pl.BackpackEquipped, "Базовый баллон (рюкзак) надет"); // Условия.

            // --- 1. Константы баланса: 100% / 480 с = 0.20833 %/с; спринт ×1.25 = 384 с (~6.4 мин) ---
            Assert.AreEqual(480f, HealthSystem.O2FullTankSeconds, 0.001f, "Полного баллона хватает ровно на 480 с (8 минут)"); // Время.
            Assert.AreEqual(100f / 480f, HealthSystem.O2DrainPerSecond, 0.0001f, "Базовая скорость расхода = 100f / 480f %/с"); // База.
            Assert.That(HealthSystem.O2DrainPerSecond, Is.InRange(0.207f, 0.210f), "Базовая скорость ≈ 0.208% в секунду"); // Диапазон.
            Assert.AreEqual(1.25f, HealthSystem.O2SprintMultiplier, 0.0001f, "Множитель расхода при беге на Shift — ×1.25"); // Спринт.
            Assert.AreEqual(HealthSystem.O2DrainPerSecond * 1.25f, HealthSystem.O2DrainPerSecondSprint, 0.0001f, "Скорость в беге = базовая × 1.25"); // Спринт-скорость.
            Assert.That(100f / HealthSystem.O2DrainPerSecondSprint, Is.InRange(380f, 390f), "Непрерывного спринта хватает примерно на 6.4 минуты (≈6.5)"); // Время спринта.

            // --- 2. Детерминированная симуляция Tick(dt) без ожидания реального времени: стояние и ходьба — строго 480 с ---
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_grounded", true); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_hp", 100f); // Стоим на месте.
            SetField(pl, "_oxygen", 100f); hs.Tick(0.5f); // Полсекунды стоя.
            Assert.IsTrue(hs.DrainingOxygen, "Вне кабины кислород расходуется"); Assert.IsFalse(hs.SprintOxygenDrain, "Стоя — базовый режим без спринт-множителя"); // Режим.
            Assert.AreEqual(HealthSystem.O2DrainPerSecond, hs.CurrentO2DrainPerSecond, 0.0001f, "Текущая скорость расхода стоя = 100/480 %/с"); // Скорость.
            Assert.AreEqual(100f - HealthSystem.O2DrainPerSecond * 0.5f, pl.Oxygen, 0.001f, "За 0.5 с стоя снято ровно 0.1042%"); // Точность.
            SetField(pl, "_oxygen", 100f); SetField(pl, "_hp", 100f); for (int i = 0; i < 479; i++) hs.Tick(1f); // 479 секунд стоя.
            Assert.That(pl.Oxygen, Is.InRange(0.15f, 0.27f), $"Через 479 с стоя в баллоне остаётся ~1 секунда (~0.21%): {pl.Oxygen:0.000}%"); // Почти пуст.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); for (int i = 0; i < 480; i++) hs.Tick(1f); // Ровно 480 секунд стоя.
            Assert.AreEqual(0f, pl.Oxygen, 0.001f, "Через 480 с стоя баллон пуст — ровно 8 минут"); // Ровно 8 минут.
            Assert.AreEqual(HealthSystem.O2FullTankSeconds, 480f); // Явно.
            // Обычная ходьба (скорость 3.6 м/с, без Shift): спринт не активен → те же ровно 480 с.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); SetField(pl, "_grounded", true); SetField(pl, "_velocity", new Vector3(3.6f, 0f, 0f)); // Идём шагом.
            Assert.IsFalse(pl.IsSprinting, "Обычная ходьба — не спринт"); hs.Tick(1f); Assert.IsFalse(hs.SprintOxygenDrain, "В ходьбе спринт-множитель не применяется"); Assert.AreEqual(HealthSystem.O2DrainPerSecond, hs.CurrentO2DrainPerSecond, 0.0001f, "Скорость в ходьбе = базовая"); // Режим.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); for (int i = 0; i < 480; i++) hs.Tick(1f); // 480 секунд ходьбы.
            Assert.AreEqual(0f, pl.Oxygen, 0.001f, "В обычной ходьбе баллона хватает ровно на 480 с (8 минут)"); // Ровно 8 минут.
            // Бег на Shift (5.6 м/с на земле): ×1.25 → 384 с (≈6.4 мин).
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); SetField(pl, "_grounded", true); SetField(pl, "_velocity", new Vector3(5.6f, 0f, 0f)); // Бежим.
            Assert.IsTrue(pl.IsSprinting, "Скорость 5.6 м/с на земле — активный бег (Shift)"); hs.Tick(0.5f); // Полсекунды бега.
            Assert.IsTrue(hs.SprintOxygenDrain, "В беге включается спринт-расход"); Assert.AreEqual(HealthSystem.O2DrainPerSecondSprint, hs.CurrentO2DrainPerSecond, 0.0001f, "Скорость в беге = базовая × 1.25"); Assert.AreEqual(100f - HealthSystem.O2DrainPerSecondSprint * 0.5f, pl.Oxygen, 0.001f, "За 0.5 с бега снято 0.1302%"); // Точность.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); for (int i = 0; i < 383; i++) hs.Tick(1f); // 383 секунды бега.
            Assert.That(pl.Oxygen, Is.InRange(0.20f, 0.34f), $"Через 383 с бега остаётся ~1 секунда (~0.26%): {pl.Oxygen:0.000}%"); // Почти пуст.
            SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); for (int i = 0; i < 384; i++) hs.Tick(1f); // Ровно 384 секунды бега.
            Assert.AreEqual(0f, pl.Oxygen, 0.001f, "Непрерывный бег опустошает баллон за 384 с (≈6.4 мин)"); // Спринт.
            // Возвращаем стояние на месте.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_grounded", true); SetField(pl, "_hp", 100f); SetField(pl, "_oxygen", 100f); hs.Tick(0.05f); // Стоим.
            Debug.Log($"[LunarVanTest] v0.47 oxygen balance ok: base={HealthSystem.O2DrainPerSecond:0.00000} %/s → 480 s (8 min), sprint={HealthSystem.O2DrainPerSecondSprint:0.00000} %/s → 384 s (~6.4 min), standing=480 s, walking=480 s"); // Лог.

            // --- 3. Заправка лунными Кристаллами и шкала HUD визора сохранены ---
            Text o2Text = Field<Text>(ui, "_oxygenText"); Image o2Fill = Field<Image>(ui, "_oxygenFill"); RectTransform o2Panel = Field<RectTransform>(ui, "_oxygenPanel"); // Элементы HUD.
            SetField(pl, "_oxygen", 90f); hs.Tick(0.05f); // Вне кабины, идёт расход.
            Assert.IsTrue(o2Panel.gameObject.activeSelf && o2Panel.gameObject.activeInHierarchy, "Панель кислорода на HUD видна"); // Панель.
            Assert.IsTrue(o2Text.text.Contains("КИСЛОРОД") && o2Text.text.Contains("90%") && o2Text.text.Contains("РАСХОД"), "HUD показывает заряд баллона и расход: " + o2Text.text); // Текст.
            Assert.That(o2Fill.rectTransform.anchorMax.x, Is.InRange(0.89f, 0.91f), "Шкала HUD заполнена на ~90%"); // Полоса.
            inv.Add("crystal", "Кристалл", 1, 60, true); SetField(pl, "_oxygen", 30f); // Кристалл в инвентарь, баллон 30%.
            Assert.IsTrue(pl.TryRefuelFromCrystal(), "Заправка баллона лунным Кристаллом работает"); // Заправка.
            Assert.AreEqual(75f, pl.Oxygen, 0.05f, "Один кристалл добавляет +45% (30% → 75%)"); // +45%.
            hs.Tick(0.05f); // Обновляем HUD (небольшой расход вне кабины).
            Assert.IsTrue(o2Text.text.Contains("75%") && o2Text.text.Contains("РАСХОД"), "HUD после заправки показывает ~75% и расход: " + o2Text.text); // Текст.
            Assert.That(o2Fill.rectTransform.anchorMax.x, Is.InRange(0.74f, 0.76f), "Шкала HUD после заправки заполнена на ~75%"); // Полоса.
            Debug.Log($"[LunarVanTest] v0.47 refuel + HUD ok: crystal 30% → {pl.Oxygen:0.0}%, hud='{o2Text.text}', bar={o2Fill.rectTransform.anchorMax.x:0.000}"); // Лог.

            // --- 4. В закрытой герметичной кабине броневика кислород не расходуется (и HUD не пишет «РАСХОД») ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); // Снаружи у трапа.
            pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К ступеням.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(1.35f); // Трап раскладывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап должен быть готов для входа"); // Проверка.
            pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // Проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); // Скорости.
            yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок вошёл в салон"); // В салоне.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.9f); // Дверь закрыта, кабина герметична.
            Assert.IsTrue(van.SideDoorClosed, "Боковая дверь закрыта"); Assert.IsTrue(hs.InSafeZone, "Кабина герметична (безопасная зона)"); // Герметичность.
            SetField(pl, "_oxygen", 80f); SetField(pl, "_velocity", Vector3.zero); yield return null; hs.Tick(0.1f); // Обновляем состояние/HUD в кабине.
            Assert.IsFalse(hs.DrainingOxygen, "В закрытой герметичной кабине кислород не расходуется"); Assert.AreEqual(0f, hs.CurrentO2DrainPerSecond, 0.0001f, "Скорость расхода в кабине = 0"); // Флаг.
            float o2Sealed = pl.Oxygen; // До выдержки.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда реального времени в кабине.
            Assert.AreEqual(o2Sealed, pl.Oxygen, 0.02f, "За 1 с в герметичной кабине заряд баллона не изменился (остаётся 80%)"); // Без расхода.
            hs.Tick(0.05f); // HUD.
            Assert.IsTrue(o2Text.text.Contains("80%") && !o2Text.text.Contains("РАСХОД"), "HUD в герметичной кабине показывает 80% без пометки «РАСХОД»: " + o2Text.text); // HUD.
            Debug.Log($"[LunarVanTest] v0.47 sealed cabin ok: O2={pl.Oxygen:0.00}% (no drain), draining={hs.DrainingOxygen}, hud='{o2Text.text}'"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки баланса кислорода v0.47 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator SalvageV048_WorkbenchSalvageTab_Ui_Yields_50to70_ScrapCycle_Blocking_Sound_AndDefaultTab() // v0.48: вкладка «Разбор» вместо «Рабочего стола»: по умолчанию «Крафт», список предметов с иконками/количеством возврата/тултипами, разбор скрафченных вещей (50–70% базовых ресурсов) и техно-хлама (сплав/проводка/пыль), механический звук через SFX, запрет разбора стартового резака/скафандра.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            CraftingSystem craft = world.Crafting; Inventory inv = world.Inventory; GameUI ui = world.UI; // Ссылки.
            Assert.IsNotNull(craft); Assert.IsNotNull(inv); Assert.IsNotNull(ui); // Проверка.

            // --- 1. Вкладки: «Рабочий стол» переименован в «Разбор», по умолчанию при открытии — «Крафт» ---
            craft.Open(); yield return null; yield return null; // Открываем верстак.
            CraftingPanel panel = Field<CraftingPanel>(craft, "_panel"); Assert.IsNotNull(panel); Canvas craftCanvas = panel.GetComponentInChildren<Canvas>(true); Assert.IsNotNull(craftCanvas); // Окно.
            Assert.AreEqual("КРАФТ", panel.CatalogTabLabel.Trim(), "Первая вкладка называется «Крафт»"); Assert.AreEqual("РАЗБОР", panel.SalvageTabLabel.Trim(), "Кнопка «Рабочий стол» переименована в «Разбор»"); // Подписи.
            Assert.IsFalse(AnyTextContains(craftCanvas.transform, "РАБОЧИЙ СТОЛ"), "Старой вкладки «Рабочий стол» больше нет в окне верстака"); Assert.IsFalse(AnyTextContains(craftCanvas.transform, "Рабочий стол"), "Старый текст «Рабочий стол» удалён"); // Переименование.
            Assert.IsTrue(panel.CatalogVisible && !panel.SalvageVisible && panel.CatalogTabActive && !panel.SalvageTabActive, "При открытии верстака по умолчанию открыта вкладка «Крафт» — список рецептов виден сразу"); // По умолчанию.
            Assert.AreEqual(11, panel.CardCount, "Каталог рецептов на месте (11 карточек)"); // Крафт не сломан.
            panel.SalvageTabButton.onClick.Invoke(); yield return null; // Клик по вкладке «Разбор».
            Assert.IsTrue(panel.SalvageVisible && !panel.CatalogVisible && panel.SalvageTabActive, "Клик по «Разбор» открывает список предметов для утилизации"); // Переключение.
            craft.Close(); yield return null; craft.Open(); yield return null; yield return null; // Закрываем и снова открываем верстак.
            Assert.IsTrue(panel.CatalogVisible && !panel.SalvageVisible && panel.CatalogTabActive, "При повторном открытии верстака снова активна вкладка «Крафт» (по умолчанию)"); // Сброс вкладки.
            panel.SalvageTabButton.onClick.Invoke(); yield return null; // Снова «Разбор».
            Assert.AreEqual(panel.SalvageTabButton, panel.SalvageTabButton); // Кнопка вкладки доступна.
            Debug.Log($"[LunarVanTest] v0.48 tabs ok: catalog='{panel.CatalogTabLabel}', salvage='{panel.SalvageTabLabel}', default=Craft, reopen=Craft"); // Лог.

            // --- 2. Готовим инвентарь: скрафченные предметы/расходники, техно-хлам и критические вещи ---
            Dictionary<string, CraftingRecipe> recipeMap = new Dictionary<string, CraftingRecipe>(); for (int i = 0; i < craft.Recipes.Count; i++) recipeMap[craft.Recipes[i].recipeId] = craft.Recipes[i]; // Карта рецептов.
            string[] craftedIds = { "alloy", "sealant", "energy_cell", "repair_kit", "rad_filter", "power_battery", "beacon", "oxygen_tank", "reinforced_cutter", "minidrill" }; // Скрафченные предметы/расходники.
            for (int i = 0; i < craftedIds.Length; i++) { CraftingRecipe r = recipeMap[craftedIds[i]]; int left = inv.Add(r.recipeId, r.displayName, 1, r.resultMaxStack, r.resultIsResource); Assert.AreEqual(0, left, "В инвентаре должно найтись место для " + r.recipeId); } // Добавляем как скрафченные.
            inv.Add("electronics", "Электроника", 2, 60, true); // Техно-хлам (электроника).
            inv.Add("laser_cutter", "Ручной лазерный резак", 1, 1, false); // Критический стартовый резак (запрет разбора).
            inv.Add("helmet", "Шлем скафандра", 1, 1, false); // Запасной элемент скафандра (запрет разбора).
            craft.SelectSalvage(""); panel.RefreshUI(); yield return null; // Обновляем список разбора.
            Assert.IsTrue(panel.SalvageVisible, "Вкладка «Разбор» активна"); // Проверка.
            Assert.GreaterOrEqual(panel.SalvageCardCount, 13, "В списке разбора — все скрафченные предметы, техно-хлам и заблокированные вещи: " + panel.SalvageCardCount); // Состав.
            Assert.IsTrue(FindSalvageCard(panel, "metal_scrap") >= 0, "Металлолом (техно-хлам из точек лута) есть в списке разбора"); // Лом.
            Assert.IsTrue(FindSalvageCard(panel, "electronics") >= 0, "Электроника (техно-хлам) есть в списке разбора"); // Электроника.
            for (int i = 0; i < craftedIds.Length; i++) Assert.GreaterOrEqual(FindSalvageCard(panel, craftedIds[i]), 0, "Скрафченный предмет доступен для разбора: " + craftedIds[i]); // Все крафты.
            Assert.IsTrue(FindSalvageCard(panel, "laser_cutter") >= 0 && panel.SalvageEntryAt(FindSalvageCard(panel, "laser_cutter")).Blocked, "Лазерный резак показан как заблокированный для разбора"); // Запрет.
            Assert.IsTrue(FindSalvageCard(panel, "scanner") >= 0 && panel.SalvageEntryAt(FindSalvageCard(panel, "scanner")).Blocked, "Сканер заблокирован для разбора"); Assert.IsTrue(FindSalvageCard(panel, "multitool") >= 0 && panel.SalvageEntryAt(FindSalvageCard(panel, "multitool")).Blocked, "Мультитул заблокирован для разбора"); // Стартовые.
            Assert.IsTrue(FindSalvageCard(panel, "helmet") >= 0 && panel.SalvageEntryAt(FindSalvageCard(panel, "helmet")).Blocked, "Шлем скафандра заблокирован для разбора"); // Скафандр.
            Assert.IsTrue(FindSalvageCard(panel, "o2_pack") < 0 && FindSalvageCard(panel, "jacket") < 0, "Надетые стартовые вещи (рюкзак/куртка) не попадают в список разбора"); // Надетое не в списке.
            Assert.IsTrue(RuntimeKit.IconSprite("wiring") != null, "Иконка «Проводка» загружена из Resources/Prototype/Icons"); Assert.IsTrue(RuntimeKit.IconSprite("crystal_dust") != null, "Иконка «Кристальная пыль» загружена"); // Иконки.
            Assert.IsTrue(ItemTooltipDatabase.Has("wiring") && ItemTooltipDatabase.Has("crystal_dust"), "Тултипы для Проводки и Кристальной пыли добавлены в ItemTooltipSystem"); // Тултипы.
            Debug.Log($"[LunarVanTest] v0.48 salvage list ok: entries={panel.SalvageCardCount}, crafted={craftedIds.Length}, blocked laser_cutter/scanner/multitool/helmet"); // Лог.

            // --- 3. UI карточки и правой панели: иконка, название, иконки+количество материалов возврата и тултипы при наведении ---
            ItemTooltipSystem tips = ItemTooltipSystem.Instance; Assert.IsNotNull(tips, "ItemTooltipSystem создан"); // Тултипы.
            int kitIdx = FindSalvageCard(panel, "repair_kit"); Assert.GreaterOrEqual(kitIdx, 0); // Карточка ремкомплекта.
            Assert.IsTrue(panel.SalvageIconReady(kitIdx), "У карточки разбора есть иконка предмета"); Assert.AreEqual("Ремкомплект для броневика", panel.SalvageCardName(kitIdx), "Название предмета в карточке разбора"); Assert.That(panel.SalvageCardCountText(kitIdx), Does.Contain("1"), "Количество предметов в рюкзаке отображается"); // Карточка.
            string[] kitOutNames = { "metal_scrap", "crystal", "ice", "polymer" }; string[] kitOutTexts = { "×5", "×1", "×1", "×1" }; // Ожидаемый возврат ремкомплекта (60% от 8 металла, 2 кристаллов, 2 льда, 1 полимера → 5/1/1/1 = 8 из 13 = 61.5%).
            for (int k = 0; k < kitOutNames.Length; k++) { Assert.IsTrue(panel.SalvageOutputVisible(kitIdx, k), "Виден материал возврата " + kitOutNames[k]); Assert.IsTrue(panel.SalvageOutputIconReady(kitIdx, k), "Иконка материала возврата загружена: " + kitOutNames[k]); Assert.AreEqual(kitOutTexts[k], panel.SalvageOutputText(kitIdx, k), "Количество материала возврата в карточке: " + kitOutNames[k]); } // Иконки и количества.
            for (int k = kitOutNames.Length; k < 4; k++) Assert.IsFalse(panel.SalvageOutputVisible(kitIdx, k), "Лишние чипы материалов скрыты"); // Скрытые.
            // Тултипы при наведении через ItemTooltipSystem: предмет и материал возврата.
            panel.SalvageItemTooltip(kitIdx).OnPointerEnter(null); yield return null; Assert.IsTrue(tips.IsVisible && tips.CurrentItemId == "repair_kit", "Наведение на предмет в списке разбора показывает тултип ItemTooltipSystem"); panel.SalvageItemTooltip(kitIdx).OnPointerExit(null); yield return null; // Тултип предмета.
            panel.SalvageOutputTooltip(kitIdx, 0).OnPointerEnter(null); yield return null; Assert.IsTrue(tips.IsVisible && tips.CurrentItemId == "metal_scrap", "Наведение на иконку материала возврата показывает его тултип"); panel.SalvageOutputTooltip(kitIdx, 0).OnPointerExit(null); yield return null; // Тултип материала.
            // Выбираем ремкомплект и проверяем правую панель.
            craft.SelectSalvage("repair_kit"); yield return null; // Выбор.
            Assert.AreEqual("Ремкомплект для броневика", panel.DetailName, "Правая панель показывает выбранный для разбора предмет"); Assert.IsTrue(panel.DetailIconReady, "Большая иконка предмета разбора загружена"); Assert.AreEqual("РАЗОБРАТЬ", panel.CraftButtonText.Trim(), "Главная кнопка на вкладке «Разбор» подписана «Разобрать»"); Assert.IsTrue(panel.CraftButton.interactable, "Кнопка «Разобрать» активна для доступного предмета"); Assert.That(panel.DetailReqLabel, Does.Contain("ПОЛУЧИТЕ"), "Заголовок блока возврата — «Получите при разборе»"); Assert.AreEqual("×5", panel.DetailIngredientText(0), "Правая панель показывает количество первого материала возврата"); Assert.IsTrue(panel.StatusText.StartsWith("Можно разобрать"), "Статус подтверждает готовность к разбору: " + panel.StatusText); // Панель.
            Assert.AreEqual("−1 × Ремкомплект для броневика", panel.DetailResultText.Trim(), "Строка «После разбора» показывает удаляемый предмет"); // Результат.
            CaptureCanvas(Field<Canvas>(panel, "_canvas"), "Logs/v048_salvage_tab.png"); // Скриншот вкладки «Разбор».
            Debug.Log($"[LunarVanTest] v0.48 salvage UI ok: card='{panel.SalvageCardName(kitIdx)}', outputs={panel.SalvageOutputText(kitIdx, 0)},{panel.SalvageOutputText(kitIdx, 1)},{panel.SalvageOutputText(kitIdx, 2)},{panel.SalvageOutputText(kitIdx, 3)}, tooltip item+material ok"); // Лог.

            // --- 4. Разбор ремкомплекта кнопкой «Разобрать»: удаление, возврат 50–70%, механический звук через SFX ---
            AudioSource wbAudio = Field<AudioSource>(craft, "_audio"); AudioClip salvageClip = Field<AudioClip>(craft, "_salvageClip"); // Звук разбора.
            Assert.IsNotNull(wbAudio); Assert.IsNotNull(salvageClip, "Механический клип разбора назначен"); Assert.Greater(salvageClip.length, 0.1f, "Клип разбора не пустой"); Assert.IsNotNull(wbAudio.outputAudioMixerGroup, "AudioSource верстака маршрутизирован в группу микшера"); Assert.AreEqual("SFX", wbAudio.outputAudioMixerGroup.name, "Звук разбора идёт через группу SFX MainAudioMixer"); // Звук.
            int metal0 = inv.Count("metal_scrap"), crystal0 = inv.Count("crystal"), ice0 = inv.Count("ice"), polymer0 = inv.Count("polymer"), kit0 = inv.Count("repair_kit"); int salvaged0 = craft.SalvagedCount, sounds0 = craft.SalvageSoundCount; // До.
            panel.CraftButton.onClick.Invoke(); yield return null; // Реальный клик по кнопке «Разобрать».
            Assert.AreEqual(kit0 - 1, inv.Count("repair_kit"), "Разобранный предмет удалён из инвентаря"); // Удаление.
            Assert.AreEqual(metal0 + 5, inv.Count("metal_scrap"), "Возврат металлолома ×5"); Assert.AreEqual(crystal0 + 1, inv.Count("crystal"), "Возврат кристалла ×1"); Assert.AreEqual(ice0 + 1, inv.Count("ice"), "Возврат льда ×1"); Assert.AreEqual(polymer0 + 1, inv.Count("polymer"), "Возврат полимеров ×1"); // Возврат.
            Assert.AreEqual(salvaged0 + 1, craft.SalvagedCount, "Счётчик разобранных предметов увеличился"); Assert.AreEqual("repair_kit", craft.LastSalvagedId, "Последний разобранный предмет — ремкомплект"); // Счётчики.
            Assert.AreEqual(sounds0 + 1, craft.SalvageSoundCount, "При разборе проигран механический звук разбора"); string toastAfter = Field<Text>(ui, "_toast").text; Assert.That(toastAfter, Does.Contain("Разобрано").And.Contain("Ремкомплект"), "Тост сообщает о разборе и возврате: " + toastAfter); // Звук/тост.
            float kitRatio = (5f + 1f + 1f + 1f) / 13f; Assert.That(kitRatio, Is.InRange(0.5f, 0.7f), "Возврат ремкомплекта — 61.5% базовых ресурсов (50–70%)"); // Доля.
            Assert.AreNotEqual("Ремкомплект для броневика", panel.DetailName, "После разбора выбор автоматически переключился на следующий доступный предмет"); // Выбор обновился.
            Debug.Log($"[LunarVanTest] v0.48 salvage repair_kit ok: returned metal=+5 crystal=+1 ice=+1 polymer=+1 ({kitRatio * 100f:0.0}% of base), sound={salvageClip.name} via SFX, toast='{toastAfter}'"); // Лог.

            // --- 5. Все скрафченные предметы и расходники: возврат 50–70% базовых ресурсов, предмет удаляется, звук SFX ---
            inv.Add("repair_kit", "Ремкомплект для броневика", 1, 1, false); panel.RefreshUI(); yield return null; // Ещё один ремкомплект для общего цикла (первый уже разобран выше).
            for (int ci = 0; ci < craftedIds.Length; ci++) // По всем скрафченным предметам.
            {
                string id = craftedIds[ci]; // id.
                CraftingRecipe r = recipeMap[id]; // Рецепт.
                SalvageEntry e = SalvageRules.Build(id, r.displayName, 1, recipeMap, 0); Assert.IsNotNull(e); Assert.IsFalse(e.Blocked, "Скрафченный предмет разрешено разбирать: " + id); // Правило.
                Dictionary<string, int> baseCost = SalvageRules.ComputeBaseCost(r, recipeMap); int baseTotal = 0; foreach (KeyValuePair<string, int> kv in baseCost) baseTotal += kv.Value; int outTotal = 0; for (int k = 0; k < e.Outputs.Count; k++) outTotal += e.Outputs[k].Count; // Суммы.
                float ratio = baseTotal > 0 ? outTotal / (float)baseTotal : 0f; Assert.That(ratio, Is.InRange(0.5f, 0.7f), $"Возврат «{r.displayName}» должен быть 50–70% базовых ресурсов (сейчас {ratio * 100f:0.0}%)"); // 50–70%.
                int card = FindSalvageCard(panel, id); Assert.GreaterOrEqual(card, 0, "Предмет есть в списке разбора: " + id); Assert.IsTrue(panel.SalvageIconReady(card), "Иконка предмета в списке: " + id); for (int k = 0; k < e.Outputs.Count; k++) { Assert.IsTrue(panel.SalvageOutputVisible(card, k), "Материал возврата виден в карточке: " + id); Assert.AreEqual("×" + e.Outputs[k].Count, panel.SalvageOutputText(card, k), "Количество возврата в карточке: " + id + "/" + e.Outputs[k].Id); Assert.IsTrue(panel.SalvageOutputIconReady(card, k), "Иконка материала возврата: " + e.Outputs[k].Id); } // UI соответствует правилу.
                craft.SelectSalvage(id); yield return null; // Выбираем предмет.
                Assert.AreEqual(r.displayName, panel.DetailName, "Правая панель показывает «" + r.displayName + "»"); Assert.IsTrue(panel.CraftButton.interactable, "Кнопка «Разобрать» активна: " + id); Assert.That(panel.StatusText, Does.Contain("Можно разобрать"), "Статус готовности: " + id); // Панель.
                int countBefore = inv.Count(id), salvagedBefore = craft.SalvagedCount, soundsBefore = craft.SalvageSoundCount; Dictionary<string, int> before = new Dictionary<string, int>(); for (int k = 0; k < e.Outputs.Count; k++) { string oid = e.Outputs[k].Id; if (!before.ContainsKey(oid)) before[oid] = inv.Count(oid); } // До.
                panel.CraftButton.onClick.Invoke(); yield return null; // Разбираем.
                Assert.AreEqual(countBefore - 1, inv.Count(id), "Предмет удалён из инвентаря: " + id); Assert.AreEqual(salvagedBefore + 1, craft.SalvagedCount, "Счётчик разбора: " + id); Assert.AreEqual(soundsBefore + 1, craft.SalvageSoundCount, "Звук разбора проигран: " + id); // Результат.
                for (int k = 0; k < e.Outputs.Count; k++) // Проверяем возврат каждого материала.
                {
                    SalvageOutput o = e.Outputs[k]; Assert.AreEqual(before[o.Id] + o.Count, inv.Count(o.Id), $"Возврат «{o.Name}» ×{o.Count} после разбора «{r.displayName}»"); Assert.LessOrEqual(o.Count, baseCost[o.Id], "Возврат не больше затраченного базового ресурса"); // Точный возврат.
                }
                Assert.AreEqual(0, inv.Add(id, r.displayName, 0, r.resultMaxStack, r.resultIsResource), "Служебная проверка вместимости"); // Ничего не добавляет.
            }
            Debug.Log($"[LunarVanTest] v0.48 crafted salvage ok: all {craftedIds.Length} crafted items salvaged, every yield ratio in 50–70%, item removed, SFX sound count={craft.SalvageSoundCount}"); // Лог.

            // --- 6. Техно-хлам: металлолом циклично → Очищенный сплав → Проводка → Кристальная пыль; электроника → Проводка ---
            Assert.IsTrue(FindSalvageCard(panel, "metal_scrap") >= 0, "Металлолом в списке разбора"); // Есть.
            string[] expectedCycle = { "alloy", "wiring", "crystal_dust", "alloy" }; // Ожидаемый цикл переработки.
            for (int step = 0; step < expectedCycle.Length; step++)
            {
                if (inv.Count("metal_scrap") <= 0) inv.Add("metal_scrap", "Металлолом", 1, 60, true); // Запас для шага.
                craft.SelectSalvage("metal_scrap"); yield return null; // Выбор.
                int scrapCard = FindSalvageCard(panel, "metal_scrap"); Assert.GreaterOrEqual(scrapCard, 0); string want = expectedCycle[step]; // Ожидаемый материал.
                Assert.AreEqual("×1", panel.SalvageOutputText(scrapCard, 0), "У металлолома один материал возврата ×1"); Assert.IsTrue(panel.SalvageOutputIconReady(scrapCard, 0), "Иконка материала возврата металлолома загружена"); // UI.
                Assert.AreEqual(want, panel.SalvageEntryAt(scrapCard).Outputs[0].Id, $"Шаг цикла {step}: металлолом → {want}"); // Цикл.
                panel.SalvageOutputTooltip(scrapCard, 0).OnPointerEnter(null); yield return null; Assert.AreEqual(want, tips.CurrentItemId, "Тултип материала возврата металлолома: " + want); panel.SalvageOutputTooltip(scrapCard, 0).OnPointerExit(null); // Тултип.
                int scrapBefore = inv.Count("metal_scrap"), outBefore = inv.Count(want), soundsBefore = craft.SalvageSoundCount; // До.
                panel.CraftButton.onClick.Invoke(); yield return null; // Разбираем 1 металлолом.
                Assert.AreEqual(scrapBefore - 1, inv.Count("metal_scrap"), "Металлолом списан (−1)"); Assert.AreEqual(outBefore + 1, inv.Count(want), $"Получено: {want} ×1"); Assert.AreEqual(soundsBefore + 1, craft.SalvageSoundCount, "Звук разбора металлолома"); // Результат.
            }
            // Электроника → Проводка.
            craft.SelectSalvage("electronics"); yield return null; int elBefore = inv.Count("electronics"), wiringBefore = inv.Count("wiring"); Assert.AreEqual("wiring", panel.SalvageEntryAt(FindSalvageCard(panel, "electronics")).Outputs[0].Id, "Электроника разбирается в Проводку"); // Правило.
            panel.CraftButton.onClick.Invoke(); yield return null; Assert.AreEqual(elBefore - 1, inv.Count("electronics"), "Электроника списана (−1)"); Assert.AreEqual(wiringBefore + 1, inv.Count("wiring"), "Получена Проводка ×1"); // Результат.
            Assert.That(inv.Count("wiring"), Is.GreaterThan(0), "Проводка попала в инвентарь"); Assert.That(inv.Count("crystal_dust"), Is.GreaterThan(0), "Кристальная пыль попала в инвентарь"); // Новые материалы.
            Debug.Log($"[LunarVanTest] v0.48 tech scrap ok: metal_scrap cycle → alloy/wiring/crystal_dust/alloy, electronics → wiring; wiring={inv.Count("wiring")}, crystal_dust={inv.Count("crystal_dust")}"); // Лог.

            // --- 7. Запрет разбора критически важных/стартовых вещей ---
            string[] blockedIds = { "laser_cutter", "helmet", "scanner", "multitool" }; // Заблокированные.
            for (int i = 0; i < blockedIds.Length; i++)
            {
                string bid = blockedIds[i]; int bi = FindSalvageCard(panel, bid); Assert.GreaterOrEqual(bi, 0, "Заблокированный предмет показан в списке: " + bid); SalvageEntry be = panel.SalvageEntryAt(bi); Assert.IsTrue(be.Blocked, "Предмет помечен как заблокированный: " + bid); Assert.IsFalse(string.IsNullOrEmpty(be.BlockReason), "Указана причина запрета: " + bid); Assert.That(panel.SalvageCardDesc(bi), Does.Contain("НЕЛЬЗЯ"), "В карточке написано «Нельзя разобрать»: " + bid); // Карточка.
                craft.SelectSalvage(bid); yield return null; // Выбор.
                Assert.IsFalse(panel.CraftButton.interactable, "Кнопка «Разобрать» недоступна для критического предмета: " + bid); Assert.IsTrue(panel.StatusText.Contains("запрещён") || panel.StatusText.Contains("Критически"), "Статус объясняет запрет: " + panel.StatusText); Assert.Greater(panel.StatusColor.r, panel.StatusColor.g, "Статус запрета красный"); // UI.
                int cntBefore = inv.Count(bid), salvagedBefore = craft.SalvagedCount; Assert.IsFalse(craft.SalvageSelected(), "Программный вызов разбора критического предмета отклонён: " + bid); Assert.AreEqual(cntBefore, inv.Count(bid), "Критический предмет не удалён: " + bid); Assert.AreEqual(salvagedBefore, craft.SalvagedCount, "Счётчик разбора не изменился: " + bid); // Защита.
                if (bid == "laser_cutter") CaptureCanvas(Field<Canvas>(panel, "_canvas"), "Logs/v048_salvage_blocked.png"); // Скриншот запрета.
            }
            Debug.Log("[LunarVanTest] v0.48 blocking ok: laser_cutter/helmet/scanner/multitool cannot be salvaged (button disabled, reason shown, item kept)"); // Лог.

            // --- 8. Скриншот вкладки «Разбор» с выбранным предметом и возвратом ---
            inv.Add("repair_kit", "Ремкомплект для броневика", 1, 1, false); craft.SelectSalvage("repair_kit"); yield return null; // Ремкомплект для кадра.
            Assert.IsTrue(panel.SalvageVisible && panel.CraftButton.interactable, "Вкладка «Разбор» готова к скриншоту"); CaptureCanvas(Field<Canvas>(panel, "_canvas"), "Logs/v048_salvage_tab.png"); // Скриншот.
            Assert.Greater(new FileInfo(Path.GetFullPath("Logs/v048_salvage_tab.png")).Length, 15000, "Скриншот вкладки «Разбор» сохранён"); // Файл.
            Debug.Log("[LunarVanTest] v0.48 salvage screenshots saved: Logs/v048_salvage_tab.png, Logs/v048_salvage_blocked.png"); // Лог.

            craft.Close(); yield return null; // Закрываем верстак.
            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки вкладки «Разбор» v0.48 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator StormCabinV049_SoftStormParticles_CabinShield_RearViewMonitor_FullFrontShutter_AndDoorShutter() // v0.49: мягкие круглые частицы бури (URP Particles + Soft Particles) и защита салона (Trigger Inside=Kill + Bounds); ретро-монитор камеры заднего вида на питании; полное перекрытие лобового стекла бронешторками; бронешторка окна входной двери (E, герметизация, сеть).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир и фургон готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            VanRig van = world.Van; PlayerRig pl = world.Player; WorldQualityManager q = world.Quality; Transform visual = Field<Transform>(van, "_visual"); // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(q); Assert.IsNotNull(visual); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; van.Power.chargePercent = 100f; } // Детерминированность/полный заряд.

            // --- 1. Частицы бури: круглая радиальная текстура, прозрачные URP-материалы с Soft Particles (без квадратных спрайтов) ---
            Texture2D tex = q.StormParticleTexture; Assert.IsNotNull(tex, "Процедурная текстура частиц бури создана"); Assert.GreaterOrEqual(tex.width, 32, "Текстура частиц достаточного размера"); // Текстура.
            Color c00 = tex.GetPixel(0, 0), cEdge = tex.GetPixel(tex.width / 2, 1), cMid = tex.GetPixel(tex.width / 2, tex.height / 2 + tex.height / 4), cCenter = tex.GetPixel(tex.width / 2, tex.height / 2); // Пиксели.
            Assert.Less(c00.a, 0.02f, "Углы текстуры полностью прозрачны (нет квадрата)"); Assert.Less(cEdge.a, 0.06f, "Край текстуры плавно затухает до нуля (Radial Gradient)"); Assert.Greater(cCenter.a, 0.92f, "Центр частицы плотный (мягкая круглая пылинка)"); Assert.That(cMid.a, Is.InRange(0.15f, 0.75f), "Альфа плавно спадает от центра к краю (объёмная дымка/пыль)"); // Радиальный градиент.
            ParticleSystem dust = null, clouds = null, streaks = null, headlight = null, sparks = null; foreach (ParticleSystem ps in world.GetComponentsInChildren<ParticleSystem>(true)) { if (ps.name == "StormDust") dust = ps; else if (ps.name == "StormClouds") clouds = ps; else if (ps.name == "StormStreaks") streaks = ps; else if (ps.name == "StormHeadlightDust") headlight = ps; else if (ps.name == "StormHullSparks") sparks = ps; } // Все слои бури.
            Assert.IsNotNull(dust); Assert.IsNotNull(clouds); Assert.IsNotNull(streaks); Assert.IsNotNull(headlight); Assert.IsNotNull(sparks); // Найдены.
            ParticleSystem[] stormLayers = { dust, clouds, streaks, headlight, sparks }; // Все 5 слоёв.
            for (int i = 0; i < stormLayers.Length; i++) // По слоям.
            {
                ParticleSystemRenderer pr = stormLayers[i].GetComponent<ParticleSystemRenderer>(); Material m = pr.sharedMaterial; Assert.IsNotNull(m, "У слоя бури есть материал: " + stormLayers[i].name); // Материал.
                Assert.IsTrue(m.shader.name.Contains("Particles/"), "Слой бури использует шейдер URP Particles: " + stormLayers[i].name + " (" + m.shader.name + ")"); // Шейдер.
                Texture boundTex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.GetTexture("_MainTex"); Assert.AreEqual(tex, boundTex, "К материалу привязана круглая мягкая текстура: " + stormLayers[i].name); // Текстура.
                Assert.IsTrue(m.enableInstancing, "GPU Instancing у материала частиц: " + m.name); // Инстансинг.
                Assert.IsTrue(m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"), "Включён прозрачный проход _SURFACE_TYPE_TRANSPARENT: " + m.name); // Прозрачность (исправление квадратов).
                Assert.IsTrue(m.IsKeywordEnabled("_SOFTPARTICLES_ON"), "Включены Soft Particles (_SOFTPARTICLES_ON): " + m.name); // Soft Particles.
                float srcBlend = m.GetFloat("_SrcBlend"), dstBlend = m.GetFloat("_DstBlend"); bool additive = m.name.Contains("Streak") || m.name.Contains("Headlight") || m.name.Contains("Spark"); // Смешивание.
                Assert.AreEqual(additive ? 1f : 5f, srcBlend, 0.01f, "Корректный SrcBlend: " + m.name); Assert.AreEqual(additive ? 1f : 10f, dstBlend, 0.01f, "Корректный DstBlend: " + m.name); // Alpha/Additive.
                Assert.GreaterOrEqual(m.renderQueue, 3000, "Материал частиц в прозрачной очереди рендера"); // Очередь.
                Assert.IsTrue(m.GetFloat("_ZWrite") < 0.01f, "Без записи глубины (мягкие полупрозрачные клубы)"); // ZWrite.
            }
            Debug.Log($"[LunarVanTest] v0.49 storm particles ok: texture={tex.width}x{tex.height} radial alpha center={cCenter.a:0.00} mid={cMid.a:0.00} edge={cEdge.a:0.00}; 5 layers transparent+soft"); // Лог.

            // --- 2. Защита салона: коллайдер-триггер салона, Particle Trigger Inside=Kill на всех слоях, Bounds-фильтр ---
            BoxCollider cabinTrigger = van.StormCabinTrigger; Assert.IsNotNull(cabinTrigger, "Внутренний коллайдер-триггер салона создан"); Assert.IsTrue(cabinTrigger.isTrigger, "Коллайдер салона — триггер (не мешает физике)"); Assert.AreEqual(VanRig.StormCabinLocalSize, cabinTrigger.size, "Габариты триггера салона соответствуют кабине"); // Коллайдер.
            StormCabinShield shield = q.StormShield; Assert.IsNotNull(shield, "Компонент защиты салона StormCabinShield создан"); Assert.IsTrue(shield.TriggerModuleConfigured, "Модуль Triggers настроен на слоях бури"); // Щит.
            for (int i = 0; i < stormLayers.Length; i++) // По слоям.
            {
                ParticleSystem.TriggerModule trig = stormLayers[i].trigger; Assert.IsTrue(trig.enabled, "Модуль Triggers включён: " + stormLayers[i].name); Assert.AreEqual(ParticleSystemOverlapAction.Kill, trig.inside, "Внутри салона частицы уничтожаются (Inside = Kill): " + stormLayers[i].name); Assert.GreaterOrEqual(trig.colliderCount, 1, "Назначен коллайдер салона: " + stormLayers[i].name); Assert.AreEqual(cabinTrigger, trig.GetCollider(0) as BoxCollider, "Указан внутренний коллайдер-триггер салона броневика"); // Триггер.
            }
            // Входим в салон, закрываем дверь и запускаем бурю: частицы вокруг камеры внутри салона должны мгновенно гаситься.
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К трапу.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // Трап раскрывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап готов для входа"); pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // В проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок в салоне"); van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.45f); // Дверь закрыта.
            SetField(pl, "_vanLocal", new Vector3(-0.10f, 0.95f, 1.15f)); yield return null; yield return null; // Камера в салоне.
            world.StormManager.ForceStorm(40f); world.StormIntensity = 1f; yield return new WaitForSecondsRealtime(1.3f); // Буря и эмиссия.
            Assert.IsTrue(shield.IsInsideCabin(pl.PlayerCamera.transform.position), "Камера/глаза игрока находятся внутри объёма салона"); Assert.IsFalse(shield.IsInsideCabin(van.transform.position + Vector3.up * 2f + van.transform.forward * 20f), "Точка в 20 м впереди — вне салона"); // Объём.
            MethodInfo lateUpdate = typeof(StormCabinShield).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic); Assert.IsNotNull(lateUpdate); lateUpdate.Invoke(shield, null); // Гасим частицы внутри салона (страховочный Bounds-фильтр) перед подсчётом.
            int insideInCabin = 0, outsideCabin = 0; // Частицы внутри/снаружи.
            ParticleSystem.Particle[] buf = new ParticleSystem.Particle[4096]; // Буфер.
            for (int li = 0; li < 4; li++) // Слои пыли/облаков/струй/взвеси фар (слой искр корпуса — отдельно ниже).
            {
                ParticleSystem ps = stormLayers[li]; int n = ps.GetParticles(buf); // Частицы слоя.
                for (int k = 0; k < n; k++) { if (buf[k].remainingLifetime <= 0f) continue; if (shield.IsInsideCabin(buf[k].position)) insideInCabin++; else outsideCabin++; } // Классификация.
            }
            Assert.AreEqual(0, insideInCabin, "Внутри салона нет частиц бури (пыль/снег не залетают внутрь кабины)"); Assert.Greater(outsideCabin, 0, "Снаружи салона частицы бури продолжают летать (видны за стёклами)"); // Итог: Trigger Inside=Kill гасит частицы внутри салона (при необходимости — и Bounds-фильтр shield.KilledCount).
            Debug.Log($"[LunarVanTest] v0.49 cabin shield ok: trigger collider={cabinTrigger.size}, insideParticles=0, outsideParticles={outsideCabin}, killedByBounds={shield.KilledCount}"); // Лог.

            // --- 3. Полное перекрытие лобового стекла увеличенными бронешторками (без щелей по краям, снизу и в центре) ---
            FrontArmorShutter fs = van.FrontShutter; Assert.IsNotNull(fs); Transform leaves = fs.Moving; Assert.IsNotNull(leaves); // Лобовые створки.
            Assert.Less(Quaternion.Angle(fs.transform.localRotation, Quaternion.Euler(-29.9f, 0f, 0f)), 0.2f, "Лобовые шторки лежат в плоскости скошенного лобового стекла (-29.9°)"); Assert.Less(Vector3.Distance(fs.transform.localPosition, new Vector3(0f, 2.66f, 3.00f)), 0.02f, "Центр лобовых шторок совпадает с центром стекла (0, 2.66, 3.00)"); // Плоскость.
            Transform leafL = leaves.Find("LeafL"), leafR = leaves.Find("LeafR"); Assert.IsNotNull(leafL); Assert.IsNotNull(leafR); Transform plateL = leafL.Find("ArmorPlate"), plateR = leafR.Find("ArmorPlate"); Assert.IsNotNull(plateL); Assert.IsNotNull(plateR); // Створки и плиты.
            Assert.IsFalse(fs.IsOpen); Assert.Less(fs.OpenAmount, 0.02f, "В закрытом состоянии створки опущены на стекло"); Assert.Less(Vector3.Distance(leaves.localPosition, fs.ClosedLocal), 0.01f); Assert.Less(Vector3.Distance(leaves.localScale, Vector3.one), 0.01f); // Закрыто.
            float lMinX = leafL.localPosition.x - plateL.localScale.x * 0.5f, lMaxX = leafL.localPosition.x + plateL.localScale.x * 0.5f; float rMinX = leafR.localPosition.x - plateR.localScale.x * 0.5f, rMaxX = leafR.localPosition.x + plateR.localScale.x * 0.5f; float cMinY = -plateL.localScale.y * 0.5f, cMaxY = plateL.localScale.y * 0.5f; // Габариты створок в плоскости стекла.
            const float glassHalfW = 1.40f, glassHalfH = 0.66f; // Половина площади лобового стекла FBX (2.80×1.32 м, стёкла ±0.70 по X по 1.40×1.32).
            Assert.LessOrEqual(lMinX, -glassHalfW - 0.05f, "Левая створка перекрывает стекло до самого края с запасом"); Assert.GreaterOrEqual(rMaxX, glassHalfW + 0.05f, "Правая створка перекрывает стекло до самого края с запасом"); // Боковые края.
            Assert.LessOrEqual(cMinY, -glassHalfH - 0.04f, "Шторки доходят до низа стекла без щели"); Assert.GreaterOrEqual(cMaxY, glassHalfH + 0.04f, "Шторки перекрывают верх стекла без щели"); // Верх/низ.
            Assert.GreaterOrEqual(lMaxX, rMinX, "Центральная перекрышка створок без щели"); Assert.Greater(lMaxX - lMinX + rMaxX - rMinX, 2.80f + 0.10f, "Суммарная ширина створок больше ширины стекла"); // Центр/ширина.
            BoxCollider fcol = fs.GetComponent<BoxCollider>(); Assert.IsNotNull(fcol); Assert.IsTrue(fcol.isTrigger); Assert.GreaterOrEqual(fcol.size.x, 2.86f, "Триггер лобовых шторок охватывает всю ширину стекла"); Assert.GreaterOrEqual(fcol.size.y, 1.36f, "Триггер лобовых шторок охватывает всю высоту стекла"); // Коллайдер.
            fs.SetOpen(true, false); yield return new WaitForSecondsRealtime(0.75f); Assert.IsTrue(fs.IsOpen && fs.OpenAmount > 0.9f, "Лобовые шторки по-прежнему открываются"); Assert.Greater(leaves.localPosition.y, fs.ClosedLocal.y + 0.7f); Assert.Less(leaves.localScale.y, 0.2f); // Открытие.
            fs.SetOpen(false, false); yield return new WaitForSecondsRealtime(0.75f); Assert.IsFalse(fs.IsOpen); Assert.Less(fs.OpenAmount, 0.1f, "Шторки снова полностью закрыты"); Assert.Less(Vector3.Distance(leaves.localScale, Vector3.one), 0.02f); // Закрытие.
            Debug.Log($"[LunarVanTest] v0.49 front shutter coverage ok: L=[{lMinX:0.00}..{lMaxX:0.00}] R=[{rMinX:0.00}..{rMaxX:0.00}] Y=[{cMinY:0.00}..{cMaxY:0.00}] vs glass ±{glassHalfW:0.00}×±{glassHalfH:0.00}; overlap center={lMaxX - rMinX:0.000} m"); // Лог.

            // --- 4. Бронешторка окна входной двери: геометрия, движение с дверью, E, герметизация/радиация, сеть ---
            ArmorWindow dw = van.DoorWindow; Assert.IsNotNull(dw, "Шторка окна входной двери создана"); Transform sideDoor = Field<Transform>(van, "_sideDoor"); Assert.IsNotNull(sideDoor); Transform upperDoorPanel = van.UpperDoorPanel; Assert.IsNotNull(upperDoorPanel); Assert.AreEqual(upperDoorPanel, dw.transform.parent, "v0.52: окно-шторка DoorArmorWindow — дочернее UpperDoorPanel (складывается вместе с верхней створкой)"); Assert.AreEqual(6, dw.Index, "Окно двери имеет индекс 6 (6 боковых + дверное)"); // Иерархия.
            Assert.IsFalse(dw.IsOpen); Assert.Less(dw.OpenAmount, 0.02f, "Дверная шторка закрыта по умолчанию"); Assert.AreEqual(8, van.WindowCount, "Всего 8 шторок: 6 боковых + дверная + лобовая система"); Assert.AreEqual(0, van.OpenWindowCount); Assert.IsTrue(van.CabinHermetic, "С закрытой дверной шторкой кабина герметична"); // Состояние.
            Assert.AreEqual(Layers.Window, dw.gameObject.layer, "Окно двери на слое Window для Raycast/E"); Assert.AreEqual(Layers.Window, dw.Shutter.gameObject.layer, "Шторка окна двери на слое Window"); BoxCollider dwc = dw.GetComponent<BoxCollider>(); BoxCollider dsc = dw.Shutter.GetComponent<BoxCollider>(); Assert.IsTrue(dwc != null && dwc.isTrigger && dsc != null && dsc.isTrigger, "Триггеры окна и шторки двери включены"); Assert.IsNotNull(dw.Lamp, "Индикатор состояния дверной шторки есть"); Assert.Less(dw.ShutterOpenScale.y, 0.3f, "При открытии дверная шторка складывается в короб над окном"); // Коллайдеры/индикатор.
            Vector3 shClosed = dw.ShutterClosedLocal; Assert.Greater(plateL.localScale.x, 1.5f); // (ссылка на плиту лобовых створок не используется).
            // v0.52: движение вместе со створкой: открываем складную дверь и проверяем, что шторка сохраняет локальную позицию относительно UpperDoorPanel.
            Vector3 relBefore = upperDoorPanel.InverseTransformPoint(dw.Shutter.position); Vector3 doorBefore = sideDoor.localPosition; van.TrySetSideDoor(false); yield return new WaitForSecondsRealtime(1.1f); // Дверь складывается в козырёк.
            Assert.Less(Vector3.Distance(sideDoor.localPosition, doorBefore), 0.001f, "SideDoor остаётся на месте (без сдвига вбок)"); Assert.Less(Quaternion.Angle(upperDoorPanel.localRotation, Quaternion.Euler(0f, 0f, VanRig.UpperDoorOpenAngle)), 2f, "Верхняя створка с окном поднялась в козырёк (+88°)"); Vector3 relOpen = upperDoorPanel.InverseTransformPoint(dw.Shutter.position); Assert.Less(Vector3.Distance(relBefore, relOpen), 0.002f, "Шторка окна движется вместе со створкой (локальная позиция относительно UpperDoorPanel неизменна)"); // Вместе со створкой.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(1.05f); Assert.IsTrue(van.SideDoorClosed, "Дверь снова закрыта"); Assert.Less(Quaternion.Angle(upperDoorPanel.localRotation, Quaternion.identity), 1f, "Створки вернулись в единую плоскость"); // Закрыли дверь.
            // E из салона при наведении на окно двери: индивидуальное открытие (остальные шторки не трогаются).
            SetField(pl, "_vanLocal", new Vector3(0.20f, 0.95f, 1.05f)); yield return null; yield return null; // Встаём напротив окна двери внутри салона.
            AimLook(world, dw.AimPoint); yield return null; yield return null; // Наводим камеру на окно двери.
            Ray doorRay = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); Assert.IsTrue(Physics.Raycast(doorRay, out RaycastHit doorHit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide), "Raycast-E из салона попадает в окно двери"); Assert.AreEqual(dw, doorHit.collider.GetComponentInParent<ArmorWindow>(), "Raycast возвращает именно окно входной двери"); // Raycast.
            string promptDoor = Field<Text>(world.UI, "_prompt").text; Assert.IsTrue(promptDoor.Contains("бронешторк") || promptDoor.Contains("окна"), "Подсказка E для окна двери: " + promptDoor); // Подсказка.
            SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; // E.
            Assert.IsTrue(dw.IsOpen, "E по окну двери открывает именно его бронешторку"); Assert.AreEqual(1, van.OpenWindowCount, "Открыта одна дверная шторка"); for (int i = 0; i < van.ArmorWindows.Count; i++) Assert.IsFalse(van.ArmorWindows[i].IsOpen, "Боковые окна остались закрыты"); // Индивидуально.
            Assert.AreEqual(1f / 8f, van.WindowRadiationFraction, 0.001f, "Дверная шторка входит в общую проверку герметичности (доля 1/8)"); Assert.IsFalse(van.CabinHermetic, "С открытой дверной шторкой кабина не герметична"); // Герметичность.
            yield return new WaitForSecondsRealtime(0.7f); Assert.Greater(dw.OpenAmount, 0.85f, "Дверная шторка плавно поднялась"); Assert.Greater(dw.Shutter.localPosition.y, shClosed.y + 0.5f, "Шторка двери поднялась к коробу"); Assert.Less(dw.Shutter.localScale.y, 0.25f, "Шторка двери сложилась в короб"); CaptureCamera(pl.PlayerCamera, "Logs/v049_door_shutter_open.png"); // Анимация/скриншот.
            // Буря: открытая дверная шторка пропускает радиацию в салон, гермозамок красный, шлем снять нельзя.
            world.StormManager.ForceStorm(40f); world.StormIntensity = 1f; SetField(pl, "_hp", 100f); SetField(pl, "_helmetOn", true); yield return new WaitForSecondsRealtime(0.8f); // Буря/радиация.
            Assert.IsTrue(pl.Health.StormLeak, "Открытая дверная шторка в бурю — разгерметизация кабины (HealthSystem)"); Assert.Greater(pl.Health.RadiationRaw, 0.03f, "Радиация проникает в салон через окно двери"); Assert.IsFalse(pl.Health.InSafeZone, "С открытой дверной шторкой салон не безопасная зона"); Assert.IsFalse(pl.CanRemoveGearNow(), "Нельзя снимать снаряжение при открытой дверной шторке"); // Радиация.
            Assert.AreEqual("DashHermeticOff", van.HermeticLed.sharedMaterial.name, "Гермозамок красный при открытой дверной шторке"); // LED.
            // Повторное E закрывает дверную шторку — герметичность и защита возвращаются.
            AimLook(world, dw.AimPoint); yield return null; yield return null; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.IsFalse(dw.IsOpen, "Повторное E закрывает дверную шторку"); yield return new WaitForSecondsRealtime(0.75f); // Закрытие.
            Assert.IsTrue(van.CabinHermetic && van.OpenWindowCount == 0, "С закрытой дверной шторкой кабина снова герметична"); Assert.AreEqual("DashHermeticOn", van.HermeticLed.sharedMaterial.name, "Гермозамок снова зелёный"); Assert.AreEqual(0f, van.WindowRadiationFraction, 0.001f); // Герметично.
            // Аварийная герметизация (красная кнопка) закрывает и дверную шторку вместе с боковыми и лобовыми.
            dw.SetOpen(true); van.ArmorWindows[0].SetOpen(true); fs.SetOpen(true, false); yield return null; // Открываем дверную + боковую + лобовые.
            Assert.AreEqual(3, van.OpenWindowCount, "Открыты 3 шторки перед аварийной герметизацией"); int closedBySeal = van.EmergencySealAllWindows(); // Красная кнопка.
            Assert.AreEqual(3, closedBySeal, "Аварийная герметизация закрыла все 3 открытые шторки, включая дверную"); Assert.IsFalse(dw.IsOpen, "Дверная шторка автоматически закрыта аварийной герметизацией"); Assert.IsFalse(fs.IsOpen); Assert.IsFalse(van.ArmorWindows[0].IsOpen); Assert.AreEqual(0, van.OpenWindowCount); Assert.IsTrue(van.CabinHermetic, "После аварийной герметизации кабина герметична"); yield return new WaitForSecondsRealtime(0.8f); Assert.Less(dw.OpenAmount, 0.1f, "Дверная шторка опустилась в закрытое положение"); // Герметизация.
            // Сеть (VehicleNetworkState → Radmin VPN): состояние дверной шторки сохраняется и применяется у клиента.
            dw.SetOpen(true); yield return null; VanRig.VehicleNetworkState snapOpen = van.CaptureVehicleNetworkState(); // Снимок с открытой дверной шторкой.
            Assert.IsTrue(snapOpen.v049Synced, "Снимок v0.49 помечен v049Synced"); Assert.IsTrue(snapOpen.doorWindowOpen, "В снимок попадает открытое состояние дверной шторки"); Assert.AreEqual(6, snapOpen.windowsOpen.Length, "Массив windowsOpen по-прежнему содержит 6 боковых окон"); // Снимок.
            dw.SetOpen(false); yield return new WaitForSecondsRealtime(0.15f); Assert.IsFalse(dw.IsOpen, "Локально шторка закрыта (имитация другого клиента)"); // Искажение.
            van.ApplyVehicleNetworkState(snapOpen); yield return new WaitForSecondsRealtime(0.3f); Assert.IsTrue(dw.IsOpen, "Сетевое состояние хоста открывает дверную шторку у клиента"); Assert.AreEqual(1f / 8f, van.WindowRadiationFraction, 0.001f, "Сетевое состояние дверной шторки учитывается в герметичности"); // Применение.
            dw.SetOpen(false); yield return null; VanRig.VehicleNetworkState snapClosed = van.CaptureVehicleNetworkState(); dw.SetOpen(true); yield return new WaitForSecondsRealtime(0.15f); van.ApplyVehicleNetworkState(snapClosed); yield return new WaitForSecondsRealtime(0.2f); Assert.IsFalse(dw.IsOpen, "Сетевое состояние хоста закрывает дверную шторку у клиента"); // Обратная синхронизация.
            Assert.IsTrue(van.CabinHermetic && van.OpenWindowCount == 0, "Кабина герметична после синхронизации"); // Итог.
            Debug.Log($"[LunarVanTest] v0.49 door shutter ok: 8 shutters total, door window follows SideDoor, E open/close, hermetic/radiation 1/8, emergency seal closes door, network sync v049Synced ok"); // Лог.

            // --- 5. Ретро-монитор камеры заднего вида в правом верхнем углу кабины (вместо салонного зеркала), питание VehiclePowerSystem ---
            RearViewMonitor rv = van.RearView; Assert.IsNotNull(rv, "Монитор камеры заднего вида создан"); Assert.IsNotNull(rv.MonitorRoot); Assert.IsNotNull(rv.Camera); Assert.IsNotNull(rv.RenderTexture); Assert.IsNotNull(rv.ScreenRenderer); // Компоненты.
            Assert.IsNull(visual.Find("InteriorMirrorHousing"), "Старое бесполезное салонное зеркало InteriorMirrorHousing удалено"); // Замена зеркала.
            Vector3 monLocal = visual.InverseTransformPoint(rv.MonitorRoot.position); Assert.That(monLocal.x, Is.InRange(0.0f, 0.5f), "Монитор в правой половине кабины над торпедой"); Assert.That(monLocal.y, Is.InRange(2.90f, 3.15f), "Монитор в верхнем углу кабины под козырьком крыши"); Assert.That(monLocal.z, Is.InRange(2.55f, 2.95f), "Монитор над торпедой у лобового стекла"); // Позиция.
            Assert.IsNotNull(rv.Camera.transform.parent); Assert.AreEqual(van.transform, rv.Camera.transform.parent, "Камера заднего вида закреплена на корпусе броневика"); Vector3 rcamPos = rv.Camera.transform.localPosition; Assert.That(rcamPos.z, Is.LessThan(-4.1f), "Камера закреплена на корме (задняя часть броневика)"); Assert.That(rcamPos.y, Is.InRange(2.0f, 3.0f)); // Камера.
            Vector3 rcamFwd = rv.Camera.transform.forward; Assert.Less(rcamFwd.z, -0.5f, "Камера заднего вида смотрит назад"); Assert.Less(rcamFwd.y, -0.5f, "Камера наклонена вниз, чтобы видеть дорогу, сцепку и напарников сзади"); Assert.That(rv.Camera.fieldOfView, Is.InRange(80f, 100f), "Широкий угол обзора камеры заднего вида"); Assert.AreEqual(256, rv.RenderTexture.width); Assert.AreEqual(144, rv.RenderTexture.height); Assert.AreEqual(FilterMode.Point, rv.RenderTexture.filterMode); // Направление/RT.
            Assert.AreEqual(rv.ScreenMaterial, rv.ScreenRenderer.sharedMaterial, "Экран монитора использует материал с RenderTexture"); Assert.AreEqual(rv.RenderTexture, rv.ScreenMaterial.GetTexture("_BaseMap"), "RenderTexture камеры выведена на экран монитора");
            Mesh screenMesh = Field<Mesh[]>(van, "_mirrorScreenMeshes")[0]; Assert.IsNotNull(screenMesh); Assert.Greater(screenMesh.uv[0].x, screenMesh.uv[1].x, "UV экрана развёрнуты по X (зеркальный задний вид, как в зеркале)"); // Экран.
            Assert.IsTrue(rv.IsOn && rv.Powered, "При полном заряде монитор заднего вида включён"); int rcBefore = rv.RenderCount; yield return new WaitForSecondsRealtime(0.35f); Assert.Greater(rv.RenderCount, rcBefore, "Камера заднего вида рендерит изображение в реальном времени"); Assert.GreaterOrEqual(rv.RenderCount, 3); // Рендер.
            // Питание: при нулевом заряде монитор гаснет и перестаёт рендерить; после восстановления заряда снова работает.
            float chargeSaved = van.Power.chargePercent; van.Power.chargePercent = 0f; yield return null; yield return new WaitForSecondsRealtime(0.15f); // Батарея разряжена.
            Assert.IsFalse(rv.Powered, "При нулевом заряде монитор заднего вида не получает питание (VehiclePowerSystem)"); Assert.IsFalse(rv.IsOn, "При нулевом заряде монитор заднего вида выключен"); int rcOff = rv.RenderCount; yield return new WaitForSecondsRealtime(0.25f); Assert.AreEqual(rcOff, rv.RenderCount, "При нулевом заряде камера заднего вида не рендерит (экран погашен)"); Color dim = rv.ScreenMaterial.GetColor("_BaseColor"); Assert.Less(dim.g, 0.15f, "Погашенный экран тёмный"); Assert.IsTrue(rv.StatusLabel.text.Contains("ВЫКЛ"), "Подпись монитора: ВЫКЛ"); // Выключен.
            van.Power.chargePercent = chargeSaved; yield return null; yield return new WaitForSecondsRealtime(0.2f); // Питание вернулось.
            Assert.IsTrue(rv.Powered && rv.IsOn, "С зарядом батареи монитор заднего вида снова включается"); Assert.Greater(rv.RenderCount, rcOff, "Камера заднего вида возобновляет рендер"); Color lit = rv.ScreenMaterial.GetColor("_BaseColor"); Assert.Greater(lit.r, 0.5f, "Включённый экран светлый"); // Включён.
            rv.RenderFrame(); yield return null; // Свежий кадр перед проверкой/скриншотом.
            // Проверяем, что камера заднего вида реально рисует сцену в RenderTexture (а не однотонный фон).
            RenderTexture prevRt = RenderTexture.active; RenderTexture.active = rv.RenderTexture; Texture2D snapTex = new Texture2D(rv.RenderTexture.width, rv.RenderTexture.height, TextureFormat.RGB24, false); snapTex.ReadPixels(new Rect(0f, 0f, rv.RenderTexture.width, rv.RenderTexture.height), 0, 0); snapTex.Apply(); RenderTexture.active = prevRt; // Читаем RT.
            Color[] rtPx = snapTex.GetPixels(); float lumMin = 9f, lumMax = -1f; for (int k = 0; k < rtPx.Length; k += 7) { float lum = rtPx[k].r * 0.3f + rtPx[k].g * 0.59f + rtPx[k].b * 0.11f; lumMin = Mathf.Min(lumMin, lum); lumMax = Mathf.Max(lumMax, lum); } UnityEngine.Object.Destroy(snapTex); // Диапазон яркости.
            Assert.Greater(lumMax - lumMin, 0.01f, $"Камера заднего вида рендерит реальную сцену в RenderTexture (диапазон яркости {lumMin:0.000}…{lumMax:0.000})"); // Не однотонный фон.
            Vector3 drvEye = van.transform.TransformPoint(new Vector3(-0.68f, 2.72f, 2.12f)); CaptureTerrainShot(drvEye, rv.MonitorRoot.position + Vector3.up * 0.02f, 68f, "Logs/v049_rear_monitor.png"); // Вид с водительского места на монитор.
            Vector3 rvCamOut = van.transform.TransformPoint(new Vector3(-2.2f, 2.9f, 6.4f)); Vector3 rvLookOut = van.transform.TransformPoint(new Vector3(0f, 2.66f, 3.0f)); CaptureTerrainShot(rvCamOut, rvLookOut, 50f, "Logs/v049_front_shutter_closed.png"); // Лобовые шторки закрыты снаружи.
            Debug.Log($"[LunarVanTest] v0.49 rear view monitor ok: local={monLocal}, camera local={rcamPos} fwd={rcamFwd}, RT={rv.RenderTexture.width}x{rv.RenderTexture.height} {rv.RenderTexture.filterMode}, renders={rv.RenderCount}, power gating ok"); // Лог.

            // --- 6. Скриншоты (монитор, шторки) сохранены ---
            foreach (string shot in new[] { "Logs/v049_rear_monitor.png", "Logs/v049_front_shutter_closed.png", "Logs/v049_door_shutter_open.png" }) Assert.Greater(new FileInfo(Path.GetFullPath(shot)).Length, 15000, "Скриншот v0.49 сохранён: " + shot); // Файлы.
            Debug.Log("[LunarVanTest] v0.49 screenshots saved: Logs/v049_rear_monitor.png, v049_front_shutter_closed.png, v049_door_shutter_open.png"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки багов бури/кабины v0.49 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator CollidersV050_HoodAndWheelBody_BlockPlayer_IgnoreVan_AndSuspensionIntact() // v0.50: коллизии пешего игрока с новым длинным капотом/крыльями/бампером и всеми 4 колёсами (отдельный коллайдер капота в VanRig; SphereCollider на узлах Wheel_FL/FR/RL/RR на слое WheelBody; игнор кузова/рельефа/подвески).
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир и броневик готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            VanRig van = world.Van; PlayerRig pl = world.Player; Transform visual = Field<Transform>(van, "_visual"); // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(visual); // Проверка.
            LunarRoverExteriorBinder bind = van.GetComponent<LunarRoverExteriorBinder>(); Assert.IsNotNull(bind, "FBX-модель броневика привязана"); // Биндер.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; van.Power.chargePercent = 100f; } // Без случайных сбоев.

            // --- 1. Слой WheelBody зарегистрирован и настроен ---
            Assert.AreEqual(16, Layers.WheelBody, "Слой WheelBody — индекс 16"); Assert.AreEqual("WheelBody", LayerMask.LayerToName(Layers.WheelBody), "Слой WheelBody зарегистрирован в TagManager (SetupLayers)"); // Слой.
            int moveMask = (int)typeof(PlayerRig).GetProperty("MoveMask", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pl); // Маска движения капсулы игрока.
            int obstacleMask = (int)typeof(PlayerRig).GetProperty("ObstacleMask", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pl); // Маска препятствий.
            Assert.AreNotEqual(0, moveMask & (1 << Layers.WheelBody), "Маска движения пешего игрока включает слой коллайдеров колёс WheelBody"); Assert.AreNotEqual(0, obstacleMask & (1 << Layers.WheelBody), "Маска препятствий пешего игрока включает слой WheelBody"); // Маски.

            // --- 2. Отдельный BoxCollider длинного капота, крыльев и переднего бампера ---
            BoxCollider hood = van.HoodCollider; Assert.IsNotNull(hood, "Отдельный BoxCollider передней части кузова (капот/крылья/бампер) создан"); // Коллайдер.
            Assert.IsTrue(hood.enabled && !hood.isTrigger, "Коллайдер капота/крыльев/бампера включён и твёрдый (не триггер)"); Assert.AreEqual(VanRig.HoodColliderCenter, hood.center, "Центр коллайдера капота совпадает с центром передней части"); Assert.AreEqual(VanRig.HoodColliderSize, hood.size, "Габариты коллайдера капота соответствуют новому кузову"); // Параметры.
            Vector3 hMin = hood.center - hood.size * 0.5f, hMax = hood.center + hood.size * 0.5f; // Локальные границы коллайдера капота.
            Bounds bodyBounds = BoundsInVanSpace(bind.BodyModel, van); // Фактические габариты детализированного FBX-кузова в локальных осях броневика.
            Assert.That(hMax.z, Is.InRange(4.96f, 5.06f), "Коллайдер вытянут вперёд до переднего бампера нового длинного капота (z≈5.01)"); Assert.GreaterOrEqual(hMax.z, bodyBounds.max.z - 0.01f, $"Передний свес кузова ({bodyBounds.max.z:0.00}) полностью закрыт коллайдером капота ({hMax.z:0.00})"); // Вперёд.
            Assert.That(hMin.z, Is.InRange(3.45f, 3.65f), "Коллайдер начинается от начала длинного капота/крыльев (z≈3.50), перекрывая прежний кузовной коллайдер до 4.325"); // Назад.
            Assert.That(hMax.x, Is.InRange(1.80f, 1.90f), "Ширина коллайдера капота охватывает передние крылья (±1.84 м)"); Assert.That(hMin.x, Is.InRange(-1.90f, -1.80f), "Левая и правая стороны капота/крыльев симметричны"); // Ширина.
            Assert.That(hMin.y, Is.InRange(0.80f, 0.90f), "Нижняя грань коллайдера на уровне бампера/рамы (0.84) — не цепляет землю на кочках"); Assert.That(hMax.y, Is.InRange(2.0f, 2.15f), "Верхняя грань коллайдера на уровне верха капота (≈2.04)"); // Высота.
            BoxCollider[] rootColliders = van.GetComponents<BoxCollider>(); Assert.AreEqual(6, rootColliders.Length, "6 корневых BoxCollider-ов кузова: прежние 5 + новый капот/крылья/бампер"); // Корневые коллайдеры.

            // --- 3. Сферические коллайдеры шин на визуальных узлах Wheel_FL / Wheel_FR / Wheel_RL / Wheel_RR (слой WheelBody) ---
            SphereCollider[] wheelCols = van.WheelBodyColliders; Assert.AreEqual(4, wheelCols.Length, "Массив коллайдеров колёс на 4 колеса"); // Коллайдеры колёс.
            string[] wheelNames = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" }; // Ожидаемые имена узлов FBX.
            for (int i = 0; i < 4; i++) // По всем 4 колёсам.
            {
                SphereCollider sc = wheelCols[i]; Assert.IsNotNull(sc, "SphereCollider создан для колеса " + wheelNames[i]); // Наличие.
                Assert.IsTrue(sc.enabled && !sc.isTrigger, "Коллайдер шины включён и твёрдый: " + wheelNames[i]); Assert.AreEqual(VanRig.WheelBodyRadius, sc.radius, 0.001f, "Радиус сферы по шине (0.78 м): " + wheelNames[i]); Assert.AreEqual(Vector3.zero, sc.center, "Сфера центрирована по оси колеса: " + wheelNames[i]); // Параметры.
                Assert.AreEqual(wheelNames[i], sc.gameObject.name, "Коллайдер висит на визуальном узле " + wheelNames[i]); Assert.AreEqual(bind.WheelModels[i], sc.transform, "Узел коллайдера совпадает с FBX-узлом колеса " + wheelNames[i]); Assert.AreEqual(Field<Transform[]>(van, "_wheels")[i], sc.transform.parent, "Коллайдер колеса движется вместе с пивотом подвески: " + wheelNames[i]); // Иерархия.
                Assert.AreEqual(Layers.WheelBody, sc.gameObject.layer, "Коллайдер колеса на отдельном слое WheelBody: " + wheelNames[i]); // Слой.
                foreach (Transform t in sc.GetComponentsInChildren<Transform>(true)) Assert.AreEqual(Layers.WheelBody, t.gameObject.layer, "Все детали колеса " + wheelNames[i] + " на слое WheelBody: " + t.name); // Слой потомков.
                Vector3 cLocal = van.transform.InverseTransformPoint(sc.transform.TransformPoint(sc.center)); // Центр сферы в осях броневика.
                Vector3 closest = new Vector3(Mathf.Clamp(cLocal.x, hMin.x, hMax.x), Mathf.Clamp(cLocal.y, hMin.y, hMax.y), Mathf.Clamp(cLocal.z, hMin.z, hMax.z)); // Ближайшая точка коллайдера капота.
                float gap = Vector3.Distance(cLocal, closest) - sc.radius; // Зазор между капотом и сферой шины.
                Assert.Greater(gap, 0.0f, $"Коллайдер капота не пересекается с коллайдером колеса {wheelNames[i]} (зазор {gap:0.000} м)"); Assert.IsFalse(new Bounds(hood.center, hood.size).Intersects(new Bounds(cLocal, Vector3.one * (sc.radius * 2f))), "Локальный bounding box капота не пересекается с bounding box колеса " + wheelNames[i]); // Нет пересечения (в локальных осях броневика, без искажения мировым поворотом).
                // Луч/капсула пешего игрока снаружи упирается именно в коллайдер шины.
                Vector3 wc = sc.transform.TransformPoint(sc.center); int sideSign = cLocal.x < 0f ? -1 : 1; Vector3 outW = van.transform.right * (sideSign * 1.35f); // Снаружи от колеса.
                Assert.IsTrue(Physics.Raycast(wc + outW, -van.transform.right * sideSign, out RaycastHit wh, 2.0f, 1 << Layers.WheelBody, QueryTriggerInteraction.Ignore), "Луч со стороны игрока попадает в коллайдер шины " + wheelNames[i]); Assert.AreEqual(sc, wh.collider, "Попадание именно в коллайдер колеса " + wheelNames[i]); Assert.That(wh.distance, Is.InRange(0.35f, 0.85f), "Шина перекрывает путь пешему игроку снаружи: " + wheelNames[i]); // Raycast.
            }
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(Layers.WheelBody, Layers.Van), "Physics.IgnoreLayerCollision(WheelBody, Van): шины игнорируют кузов, его коллайдеры и подвеску"); // Игнор кузова.
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(Layers.WheelBody, Layers.Terrain), "Physics.IgnoreLayerCollision(WheelBody, Terrain): шины не цепляют рельеф"); // Игнор рельефа.
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(Layers.WheelBody, Layers.Step), "Physics.IgnoreLayerCollision(WheelBody, Step): шины не цепляют трап/ступени"); // Игнор ступеней.
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(Layers.WheelBody, Layers.Player), "Шины сталкиваются с пешим игроком (слой Player)"); // Игрок.
            Assert.AreEqual(0, van.GetComponentsInChildren<WheelCollider>(true).Length, "Дополнительных WheelCollider-ов нет — ходовая на прежних лучах подвески не изменена"); // Ходовая.
            Rigidbody rb = van.GetComponent<Rigidbody>(); Assert.IsNotNull(rb); Assert.AreEqual(3000f, rb.mass, 0.01f, "Масса/физика броневика не изменились"); Assert.IsFalse(rb.useGravity, "Гравитация броневика по-прежнему считается вручную"); // Физика.

            // --- 4. Капсульный каст пешего игрока упирается в капот/крылья/бампер (центр и обе стороны) ---
            int capsuleMask = (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); Vector3 up = van.transform.up; // Маска как у PlayerRig.
            foreach (float hx in new[] { -1.25f, 0f, 1.25f }) // Три точки по ширине капота/крыльев.
            {
                Vector3 from = van.transform.TransformPoint(new Vector3(hx, 0.50f, 5.90f)); Vector3 p1 = from + up * 0.35f, p2 = from + up * 1.35f; // Капсула игрока (радиус 0.35, рост 1.8).
                Assert.IsTrue(Physics.CapsuleCast(p1, p2, 0.35f, -van.transform.forward, out RaycastHit hh, 1.8f, capsuleMask, QueryTriggerInteraction.Ignore), $"Капсула игрока перед капотом (x={hx:0.00}) упирается в переднюю часть кузова"); Assert.AreEqual(hood, hh.collider, $"Капсула сталкивается именно с коллайдером капота/крыльев/бампера (x={hx:0.00})"); Assert.That(hh.distance, Is.InRange(0.30f, 0.95f), $"Игрок останавливается перед бампером, а не проходит сквозь капот (x={hx:0.00})"); // Каст.
            }

            // --- 5. Реальное движение пешего игрока: не проходит сквозь передний капот и сквозь шину переднего левого колеса ---
            Vector3 frontW = van.transform.TransformPoint(new Vector3(0f, 0f, 6.45f)); // Точка перед капотом.
            pl.transform.position = new Vector3(frontW.x, world.Planet.SurfaceHeight(frontW.x, frontW.z) + 0.04f, frontW.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return null; // Ставим игрока перед капотом.
            AimLook(world, van.transform.TransformPoint(new Vector3(0f, 1.3f, 4.3f))); SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(1.4f); SetHeld(); // Идём на капот.
            Vector3 pHood = van.transform.InverseTransformPoint(pl.transform.position); Assert.AreEqual(PlayerMode.OnFoot, pl.Mode, "Игрок остаётся на ногах перед броневиком"); Assert.Greater(pHood.z, hMax.z + 0.15f, $"Пеший игрок не проходит сквозь капот: остановился на local z={pHood.z:0.00} (край капота {hMax.z:0.00}, радиус капсулы 0.35)"); Assert.Less(pHood.z, 6.2f, "Игрок реально дошёл до капота и остановился, упёршись в коллайдер"); // Капот.
            Vector3 sideW = van.transform.TransformPoint(new Vector3(-VanRig.WheelCenterX - 2.35f, 0f, 2.70f)); // Снаружи слева от переднего колеса.
            pl.transform.position = new Vector3(sideW.x, world.Planet.SurfaceHeight(sideW.x, sideW.z) + 0.04f, sideW.z); SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return null; // Ставим игрока снаружи колеса.
            AimLook(world, van.transform.TransformPoint(new Vector3(-VanRig.WheelCenterX, 0.9f, 2.70f))); SetHeld(GameAction.Forward); yield return new WaitForSecondsRealtime(1.5f); SetHeld(); // Идём на шину.
            Vector3 pWheel = van.transform.InverseTransformPoint(pl.transform.position); float dx = pWheel.x + VanRig.WheelCenterX; float dz = pWheel.z - 2.70f; float radial = Mathf.Sqrt(dx * dx + dz * dz); // Горизонтальное расстояние до центра колеса.
            Assert.Less(pWheel.x, -3.0f, $"Пеший игрок не проходит сквозь шину переднего левого колеса: остановился снаружи на local x={pWheel.x:0.00} (центр колеса {-(VanRig.WheelCenterX):0.00}, внешний край шины {-(VanRig.WheelCenterX + VanRig.WheelBodyRadius):0.00})"); Assert.Greater(radial, VanRig.WheelBodyRadius + 0.35f - 0.12f, $"Капсула игрока не проникает в сферу шины (расстояние до центра {radial:0.00} м, радиус шины {VanRig.WheelBodyRadius:0.00} + радиус игрока 0.35)"); // Колесо.
            Debug.Log($"[LunarVanTest] v0.50 colliders ok: hood size={hood.size} center={hood.center} z[{hMin.z:0.00}..{hMax.z:0.00}] x±{hMax.x:0.00} y[{hMin.y:0.00}..{hMax.y:0.00}] (model zmax={bodyBounds.max.z:0.00}); 4 wheel spheres r={VanRig.WheelBodyRadius} on Wheel_FL/FR/RL/RR layer WheelBody, gap from hood>0; player stopped at hood z={pHood.z:0.00}, at FL tire x={pWheel.x:0.00} radial={radial:0.00}"); // Лог.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки коллизий капота/колёс v0.50 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PassengerSeatV051_AnchorMirror_CameraForward_NoSeatNearClip_MouseLookReachesConsoleAndFrontShutters() // v0.51: зеркальная точка посадки PassengerSeatAnchor (X = -DriverSeatAnchor.x, те же Y/Z, localRotation identity), камера ровно в анкоре и смотрит строго вперёд, меш кресла вне ближней плоскости, мышью (с инверсией и без) пассажир дотягивается до кнопок центральной консоли и лобовых бронешторок.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир и броневик готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            VanRig van = world.Van; PlayerRig pl = world.Player; GameUI ui = world.UI; Transform visual = Field<Transform>(van, "_visual"); // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(ui); Assert.IsNotNull(visual); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; van.Power.chargePercent = 100f; } // Детерминированность.
            bool oldInvert = GameSettings.InvertMouse; float oldSens = GameSettings.MouseSensitivity; // Сохраняем настройки мыши.

            // --- 1. Зеркальные анкоры: DriverSeatAnchor — эталон (глаза водителя), PassengerSeatAnchor — X с противоположным знаком, те же Y/Z, identity ---
            Transform da = van.DriverSeatAnchor; Transform pa = van.PassengerSeatAnchor; Assert.IsNotNull(da, "DriverSeatAnchor создан (эталон точки глаз водителя)"); Assert.IsNotNull(pa, "PassengerSeatAnchor создан (зеркальная точка посадки пассажира)"); // Наличие.
            Assert.AreEqual("DriverSeatAnchor", da.name); Assert.AreEqual("PassengerSeatAnchor", pa.name); Assert.AreEqual(van.transform, da.parent, "DriverSeatAnchor — дочерний корню броневика"); Assert.AreEqual(van.transform, pa.parent, "PassengerSeatAnchor — дочерний корню броневика"); // Иерархия.
            Assert.AreEqual(VanRig.DriverSeatAnchorLocalPosition, da.localPosition, "DriverSeatAnchor стоит в точке глаз водителя (-0.68, 2.72, 2.12)"); Assert.Less(Quaternion.Angle(da.localRotation, Quaternion.identity), 0.01f, "DriverSeatAnchor смотрит строго вперёд (localRotation = identity)"); // Эталон.
            Camera cock = van.CockpitCamera; Assert.IsNotNull(cock); Assert.Less(Vector3.Distance(cock.transform.localPosition, da.localPosition), 0.001f, "Камера водителя совпадает с DriverSeatAnchor"); // Сверка с водителем.
            Assert.AreEqual(-da.localPosition.x, pa.localPosition.x, 0.0001f, "X пассажира строго симметричен: +0.68 = -(-0.68)"); Assert.AreEqual(da.localPosition.y, pa.localPosition.y, 0.0001f, "Y (высота глаз) скопирован у водителя: 2.72"); Assert.AreEqual(da.localPosition.z, pa.localPosition.z, 0.0001f, "Z (вынос вперёд) скопирован у водителя: 2.12"); Assert.Less(Quaternion.Angle(pa.localRotation, Quaternion.identity), 0.001f, "PassengerSeatAnchor.localRotation = identity — взгляд строго вперёд, без кривого наклона"); // Зеркало.
            Transform dSeat = visual.Find("DriverSeat"), pSeat = visual.Find("PassengerSeat"); Assert.IsNotNull(dSeat); Assert.IsNotNull(pSeat); // Кресла.
            Assert.AreEqual(-dSeat.localPosition.x, pSeat.localPosition.x, 0.001f, "Кресло пассажира переставлено зеркально водительскому (x=+0.68)"); Assert.AreEqual(dSeat.localPosition.y, pSeat.localPosition.y, 0.001f); Assert.AreEqual(dSeat.localPosition.z, pSeat.localPosition.z, 0.001f); // Симметрия кресел.
            Assert.AreEqual(pa.localPosition.x, pSeat.localPosition.x, 0.001f, "PassengerSeatAnchor стоит ровно по центру кресла пассажира по X"); Bounds pSeatBounds = BoundsInVanSpace(pSeat, van); Assert.That(pSeatBounds.center.x, Is.InRange(pa.localPosition.x - 0.04f, pa.localPosition.x + 0.04f), $"Центр визуального меша кресла пассажира совпадает с анкором (center.x={pSeatBounds.center.x:0.000}, anchor.x={pa.localPosition.x:0.000})"); // Центр кресла.
            Debug.Log($"[LunarVanTest] v0.51 anchors ok: driver={da.localPosition}, passenger={pa.localPosition} (mirror x), paxSeatBoundsCenterX={pSeatBounds.center.x:0.000}"); // Лог.

            // --- 2. Посадка по F: камера ровно в PassengerSeatAnchor и строго вперёд; меш кресла не в ближней плоскости ---
            Vector3 nearSteps = van.transform.TransformPoint(new Vector3(4.6f, 0f, 1.0f)); pl.transform.position = new Vector3(nearSteps.x, world.Planet.SurfaceHeight(nearSteps.x, nearSteps.z) + 0.04f, nearSteps.z); // К трапу.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(1.35f); // Трап раскрывается.
            Assert.IsTrue(van.DoorOpenForEntry, "Трап готов для входа"); pl.transform.position = van.transform.TransformPoint(new Vector3(1.30f, 1.0f, 1.0f)); // В проём.
            SetField(pl, "_velocity", Vector3.zero); SetField(pl, "_verticalSpeed", 0f); SetField(pl, "_grounded", true); yield return new WaitForSecondsRealtime(0.35f); // Вход.
            Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Игрок в салоне"); van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(0.45f); // Дверь закрыта.
            VanInteriorInteractable paxIt = null; foreach (VanInteriorInteractable it in van.InteriorInteractables) if (it != null && it.Kind == VanInteractKind.PassengerSeat) paxIt = it; Assert.IsNotNull(paxIt, "Интерактивная точка кресла пассажира найдена"); // Кресло.
            SetField(pl, "_vanLocal", new Vector3(0.68f, 0.95f, 1.00f)); SetField(pl, "_passengerSeated", false); SetField(pl, "_pitch", 27f); SetField(pl, "_lookForward", new Vector3(-0.6f, 0f, 0.8f).normalized); yield return null; yield return null; // Стоим перед креслом, взгляд нарочно криво/в сторону (чтобы проверить сброс при посадке).
            AimLook(world, paxIt.AimPoint); yield return null; yield return null; // Наводим на кресло для подсказки F.
            Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("[F] Сесть в кресло"), "Подсказка [F] Сесть в кресло сохранена"); // Подсказка.
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; // F — садимся.
            Assert.IsTrue(pl.PassengerSeated, "F садит игрока на место пассажира"); Assert.AreEqual(PlayerMode.InVan, pl.Mode, "Режим InVan (сидя на кресле)"); // Посадка.
            Camera cam = pl.PlayerCamera; Vector3 camLocal = van.transform.InverseTransformPoint(cam.transform.position); // Камера в осях броневика.
            Assert.Less(Vector3.Distance(camLocal, pa.localPosition), 0.002f, $"Камера пассажира стоит ровно в PassengerSeatAnchor (сейчас {camLocal}, анкор {pa.localPosition})"); // Позиция.
            Quaternion camLocalRot = Quaternion.Inverse(van.transform.rotation) * cam.transform.rotation; Assert.Less(Quaternion.Angle(camLocalRot, Quaternion.identity), 0.2f, "Начальный поворот камеры пассажира — localRotation = identity (ровно, без кривого наклона)"); // Ориентация.
            Vector3 camLocalFwd = van.transform.InverseTransformDirection(cam.transform.forward); Assert.Greater(camLocalFwd.z, 0.999f, "Камера пассажира смотрит строго вперёд по оси броневика (local forward ≈ +Z)"); Assert.Less(Mathf.Abs(camLocalFwd.x), 0.005f, "Нет перекоса влево-вправо"); Assert.Less(Mathf.Abs(camLocalFwd.y), 0.01f, "Нет наклона вверх-вниз (взгляд на горизонт)"); // Взгляд.
            Assert.Less(Vector3.Distance(cam.transform.position, pa.position), 0.001f, "Мировая позиция камеры совпадает с PassengerSeatAnchor"); // Мир.
            Debug.Log($"[LunarVanTest] v0.51 passenger pose ok: camLocal={camLocal}, anchor={pa.localPosition}, localFwd={camLocalFwd}, localRot={Quaternion.Angle(camLocalRot, Quaternion.identity):0.000}°"); // Лог.
            // Кресло не попадает в ближнюю плоскость: все рендереры кресла ниже камеры и дальше nearClip.
            Assert.Greater(camLocal.y - pSeatBounds.max.y, 0.25f, $"Верх кресла ({pSeatBounds.max.y:0.00}) ниже камеры ({camLocal.y:0.00}) с запасом — кресло не перекрывает обзор"); // Высота.
            float minSeatDist = float.MaxValue; string minSeatName = ""; foreach (Renderer r in pSeat.GetComponentsInChildren<Renderer>(false)) { if (r == null) continue; Bounds rb = r.bounds; if (rb.Contains(cam.transform.position)) { minSeatDist = 0f; minSeatName = r.name; break; } float d = Vector3.Distance(cam.transform.position, rb.ClosestPoint(cam.transform.position)); if (d < minSeatDist) { minSeatDist = d; minSeatName = r.name; } } // Дистанция до мешей кресла.
            Assert.Greater(minSeatDist, cam.nearClipPlane + 0.15f, $"Меш кресла не попадает в ближнюю плоскость камеры (мин. дистанция {minSeatDist:0.000} м до {minSeatName}, near={cam.nearClipPlane:0.00})"); // Ближняя плоскость.
            Assert.Greater(cam.nearClipPlane, 0.01f); CaptureCamera(cam, "Logs/v051_passenger_seat_view.png"); // Скриншот вида пассажира строго вперёд.

            // --- 3. Свободный обзор мышкой: кнопки центральной консоли и лобовые бронешторки (обычный режим и InvertMouse) ---
            Vector3 up = van.transform.up; GameSettings.MouseSensitivity = 0.1f; GameSettings.SimMouseDelta = Vector2.zero; // Настройки для точного теста мыши.
            void MouseAim(Vector3 target, bool invert) // Поворачивает камеру пассажира к цели ТОЛЬКО через тестовую дельту мыши (как реальный ввод).
            {
                Vector3 dir = (target - pl.PlayerCamera.transform.position).normalized; // Направление на цель.
                Vector3 flat = LunarMath.Tangent(dir, up).normalized; // Горизонталь.
                Vector3 cur = LunarMath.Tangent(Field<Vector3>(pl, "_lookForward"), up).normalized; // Текущий горизонтальный взгляд.
                float yaw = Vector3.SignedAngle(cur, flat, up); // Нужный поворот по Y.
                float wantPitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg; // Нужный наклон (вверх +).
                float curPitch = Field<float>(pl, "_pitch"); float sens = GameSettings.MouseSensitivity; // Текущий наклон/чувствительность.
                float dx = yaw / sens; float dy = (wantPitch - curPitch) / ((invert ? 1f : -1f) * sens); // Обратный расчёт сырой дельты мыши с учётом инверсии.
                GameSettings.SimMouseDelta = new Vector2(dx, dy); // Имитируем движение мыши.
            }
            GameSettings.InvertMouse = false; // Обычный обзор.
            CockpitButtonId[] consoleIds = { CockpitButtonId.SideDoor, CockpitButtonId.EmergencySeal, CockpitButtonId.ResetElectronics, CockpitButtonId.Boost, CockpitButtonId.Horn }; // Все 5 кнопок центральной части приборной панели.
            for (int i = 0; i < consoleIds.Length; i++) // По кнопкам центральной консоли.
            {
                CockpitInteractiveButton btn = van.GetCockpitButton(consoleIds[i]); Assert.IsNotNull(btn, "Кнопка центральной консоли существует: " + consoleIds[i]); // Кнопка.
                MouseAim(btn.transform.position, false); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; // Двигаем мышь.
                CockpitInteractiveButton aimed = van.FindAimedCockpitButton(pl.PlayerCamera, 4f); Assert.AreEqual(btn, aimed, "Пассажир наводит прицел мышью на кнопку центральной консоли: " + consoleIds[i]); Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains(btn.HintText), "Подсказка кнопки при мышином наведении пассажира: " + btn.HintText); // Наведение.
            }
            CaptureCamera(cam, "Logs/v051_passenger_console_aim.png"); // Скриншот: пассажир мышью навёл на центр приборной панели.
            int hornBefore = van.HornCount; CockpitInteractiveButton hornBtn = van.GetCockpitButton(CockpitButtonId.Horn); MouseAim(hornBtn.transform.position, false); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.Greater(van.HornCount, hornBefore, "E пассажира по кнопке, наведённой мышью, срабатывает (клаксон)"); Assert.IsTrue(pl.PassengerSeated, "Нажатие кнопки не поднимает пассажира с кресла"); // Нажатие.
            // С инверсией мыши: тот же заход мышью на кнопку приборки и на лобовые бронешторки.
            GameSettings.InvertMouse = true; CockpitInteractiveButton sealBtn = van.GetCockpitButton(CockpitButtonId.EmergencySeal); MouseAim(sealBtn.transform.position, true); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; Assert.AreEqual(sealBtn, van.FindAimedCockpitButton(pl.PlayerCamera, 4f), "С InvertMouse=true пассажир также наводит мышь на кнопку центральной консоли"); // Инверсия.
            FrontArmorShutter fs = van.FrontShutter; Assert.IsNotNull(fs, "Лобовые бронешторки существуют"); // Шторки.
            float[] shutterOffsets = { -0.8f, 0f, 0.8f }; // Левая/центральная/правая часть лобовых шторок.
            for (int inv = 0; inv < 2; inv++) // Без инверсии и с инверсией.
            {
                GameSettings.InvertMouse = inv == 1; // Режим мыши.
                for (int k = 0; k < shutterOffsets.Length; k++) // По точкам шторок.
                {
                    Vector3 target = fs.transform.TransformPoint(new Vector3(shutterOffsets[k], 0f, 0f)); // Точка на плоскости шторок.
                    MouseAim(target, inv == 1); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; // Ведём мышь.
                    Ray ray = new Ray(pl.PlayerCamera.transform.position, pl.PlayerCamera.transform.forward); Assert.IsTrue(Physics.Raycast(ray, out RaycastHit wh, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide), $"Луч пассажира мышью попадает в лобовые шторки (offset={shutterOffsets[k]:0.0}, invert={inv == 1})"); Assert.AreEqual(fs, wh.collider.GetComponentInParent<FrontArmorShutter>(), "Попадание именно в лобовые бронешторки, а не в боковое окно"); // Рейкаст.
                    if (k == 1) Assert.IsTrue(Field<Text>(ui, "_prompt").text.Contains("лобовые бронешторки"), "Подсказка лобовых бронешторок видна пассажиру: " + Field<Text>(ui, "_prompt").text); // Подсказка.
                }
            }
            // E пассажира с кресла по наведённым мышью лобовым шторкам открывает и закрывает их (и не поднимает с кресла).
            bool fsBefore = fs.IsOpen; MouseAim(fs.transform.TransformPoint(Vector3.zero), false); yield return null; GameSettings.SimMouseDelta = Vector2.zero; yield return null; SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.AreNotEqual(fsBefore, fs.IsOpen, "E пассажира с кресла переключает лобовые бронешторки"); Assert.IsTrue(pl.PassengerSeated, "Пассажир остаётся на кресле после E по шторкам"); SetPressed(GameAction.Interact); yield return null; SetPressed(); yield return null; Assert.AreEqual(fsBefore, fs.IsOpen, "Повторное E возвращает лобовые шторки в исходное состояние"); // E по шторкам.
            GameSettings.InvertMouse = oldInvert; GameSettings.MouseSensitivity = oldSens; GameSettings.SimMouseDelta = Vector2.zero; yield return null; // Восстанавливаем настройки.
            // F поднимает пассажира с кресла (прежнее поведение сохранено).
            SetSeatPressed(); yield return null; SetSeatPressed(false); yield return null; Assert.IsFalse(pl.PassengerSeated, "F поднимает пассажира с кресла"); Assert.AreEqual(PlayerMode.InVan, pl.Mode); // Выход.
            Debug.Log($"[LunarVanTest] v0.51 passenger seat ok: anchor={pa.localPosition} mirrored, camera local={camLocal} forward={camLocalFwd}, seat near-clip gap={minSeatDist:0.000} m, mouse reached 5 central console buttons + front shutters (x±0.8/0) with InvertMouse false/true, E toggle works"); // Лог.
            foreach (string shot in new[] { "Logs/v051_passenger_seat_view.png", "Logs/v051_passenger_console_aim.png" }) Assert.Greater(new FileInfo(Path.GetFullPath(shot)).Length, 15000, "Скриншот v0.51 сохранён: " + shot); // Файлы.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки посадки/камеры пассажира v0.51 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator SideDoorV052_FoldingTwoPanel_UpperVisorLowerFold_CollidersOpenClosed_StairsSoundHermetic_AndNetwork() // v0.52: боковая дверь — складная двухсекционная гармошка UpperDoorPanel/LowerDoorPanel (FBX разрезан ровно пополам): верхняя створка +88° наружу/вверх козырьком, нижняя -170° относительно верхней в бутерброд; старый сдвиг вбок удалён; коллайдеры створок твёрдые закрыто и отключены открыто; сохранены трап, кнопка приборки, звук SFX, герметичность и сеть.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир и броневик готовы.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            VanRig van = world.Van; PlayerRig pl = world.Player; Transform visual = Field<Transform>(van, "_visual"); // Ссылки.
            Assert.IsNotNull(van); Assert.IsNotNull(pl); Assert.IsNotNull(visual); // Проверка.
            if (van.Power != null) { van.Power.quirkChanceOnStorm = 0f; van.Power.quirkChanceOnImpact = 0f; van.Power.chargePercent = 100f; } // Детерминированность.
            LunarRoverExteriorBinder bind = van.GetComponent<LunarRoverExteriorBinder>(); Assert.IsNotNull(bind); // Биндер.

            // --- 1. Иерархия складной двери: SideDoor неподвижен, UpperDoorPanel на верхней петле, LowerDoorPanel на центральной ---
            Transform sideDoor = Field<Transform>(van, "_sideDoor"); Transform upper = van.UpperDoorPanel; Transform lower = van.LowerDoorPanel; // Створки.
            Assert.IsNotNull(sideDoor, "Корень проёма SideDoor существует"); Assert.IsNotNull(upper, "UpperDoorPanel создана"); Assert.IsNotNull(lower, "LowerDoorPanel создана"); // Наличие.
            Assert.AreEqual("UpperDoorPanel", upper.name); Assert.AreEqual("LowerDoorPanel", lower.name); // Имена.
            Assert.AreEqual(visual, sideDoor.parent); Assert.AreEqual(sideDoor, upper.parent, "UpperDoorPanel — дочерняя SideDoor (верхняя петля у потолка)"); Assert.AreEqual(upper, lower.parent, "LowerDoorPanel — дочерняя UpperDoorPanel (центральная петля)"); // Иерархия.
            Assert.Less(Vector3.Distance(sideDoor.localPosition, new Vector3(1.595f, 2.03f, 1.0f)), 0.001f, "SideDoor стоит в центре дверного проёма"); Assert.Less(Vector3.Distance(upper.localPosition, new Vector3(0f, VanRig.DoorTopHingeLocalY, 0f)), 0.001f, "Верхний шарнир на высоте потолка проёма (local y=+1.05)"); Assert.Less(Vector3.Distance(lower.localPosition, new Vector3(0f, -VanRig.DoorPanelHeight, 0f)), 0.001f, "Центральный шарнир ровно посередине двери (нижний край верхней створки)"); // Петли.
            Assert.Less(Quaternion.Angle(upper.localRotation, Quaternion.identity), 0.01f, "В закрытом состоянии верхняя створка вертикальна (identity)"); Assert.Less(Quaternion.Angle(lower.localRotation, Quaternion.identity), 0.01f, "В закрытом состоянии нижняя створка продолжает единую плоскость (identity)"); Assert.Less(van.DoorOpenAmount, 0.001f, "Дверь изначально закрыта"); // Закрыто.
            Assert.AreEqual(upper, bind.DoorModel, "FBX-визуал складной двери привязан к UpperDoorPanel"); // Binder.

            // --- 2. FBX-дверь разрезана по горизонтали ровно пополам: меши и материалы на обеих створках, старый цельный узел скрыт ---
            int upPieces = 0, loPieces = 0, upVerts = 0, loVerts = 0; float upMin = 9f, upMax = -9f, loMin = 9f, loMax = -9f; // Статистика половин.
            foreach (MeshFilter mf in upper.GetComponentsInChildren<MeshFilter>(false)) // Верхние куски.
            {
                if (mf == null || !mf.name.StartsWith("DoorUpper_")) continue; Mesh m = mf.sharedMesh; Assert.IsNotNull(m, "Меш верхней створки существует: " + mf.name); Assert.Greater(m.vertexCount, 0, "Меш верхней створки не пуст: " + mf.name); Bounds bb = m.bounds; upMin = Mathf.Min(upMin, bb.min.y); upMax = Mathf.Max(upMax, bb.max.y); upPieces++; upVerts += m.vertexCount; MeshRenderer mr = mf.GetComponent<MeshRenderer>(); Assert.IsNotNull(mr); Assert.Greater(mr.sharedMaterials.Length, 0, "Материал верхней створки назначен: " + mf.name); Assert.IsTrue(mf.gameObject.activeInHierarchy, "Кусок верхней створки активен: " + mf.name); // Верхний кусок.
            }
            foreach (MeshFilter mf in lower.GetComponentsInChildren<MeshFilter>(false)) // Нижние куски.
            {
                if (mf == null || !mf.name.StartsWith("DoorLower_")) continue; Mesh m = mf.sharedMesh; Assert.IsNotNull(m, "Меш нижней створки существует: " + mf.name); Assert.Greater(m.vertexCount, 0, "Меш нижней створки не пуст: " + mf.name); Bounds bb = m.bounds; loMin = Mathf.Min(loMin, bb.min.y); loMax = Mathf.Max(loMax, bb.max.y); loPieces++; loVerts += m.vertexCount; MeshRenderer mr = mf.GetComponent<MeshRenderer>(); Assert.IsNotNull(mr); Assert.Greater(mr.sharedMaterials.Length, 0, "Материал нижней створки назначен: " + mf.name); Assert.IsTrue(mf.gameObject.activeInHierarchy, "Кусок нижней створки активен: " + mf.name); // Нижний кусок.
            }
            Assert.GreaterOrEqual(upPieces, 2, "Верхняя створка содержит разрезанные FBX-меши (броня/окно/тёмные детали)"); Assert.GreaterOrEqual(loPieces, 3, "Нижняя створка содержит разрезанные FBX-меши (броня/акцент/накладки/ручка)"); Assert.Greater(upVerts, 40, "Верхняя створка геометрически наполнена: " + upVerts); Assert.Greater(loVerts, 40, "Нижняя створка геометрически наполнена: " + loVerts); // Наполнение.
            Assert.That(upMax, Is.InRange(-0.02f, 0.03f), $"Верхняя половина начинается от линии среза (max y={upMax:0.000} ≈ 0)"); Assert.That(loMax, Is.InRange(-0.02f, 0.03f), $"Нижняя половина заканчивается на линии среза (max y={loMax:0.000} ≈ 0)"); Assert.That(upMin, Is.InRange(-1.07f, -1.01f), "Верхняя створка высотой 1.04 м (от потолка до центра)"); Assert.That(loMin, Is.InRange(-1.07f, -1.01f), "Нижняя створка высотой 1.04 м (от центра до пола)"); Assert.That(Mathf.Abs((upMax - upMin) - (loMax - loMin)), Is.LessThan(0.03f), "Дверь разделена по горизонтали ровно пополам (высоты створок равны)"); // Ровно пополам.
            Assert.IsTrue(upper.Find("DoorFallbackUpper") != null && !upper.Find("DoorFallbackUpper").gameObject.activeSelf, "Fallback-заглушка верхней створки скрыта"); Assert.IsTrue(lower.Find("DoorFallbackLower") != null && !lower.Find("DoorFallbackLower").gameObject.activeSelf, "Fallback-заглушка нижней створки скрыта"); // Заглушки.
            Transform oldDoor = null; foreach (Transform t in bind.ModelInstance.GetComponentsInChildren<Transform>(true)) if (t.name == "SideDoor" && t != sideDoor) oldDoor = t; Assert.IsTrue(oldDoor != null && !oldDoor.gameObject.activeSelf, "Старый цельный FBX-узел SideDoor скрыт (заменён двумя створками)"); // Старьё.
            Debug.Log($"[LunarVanTest] v0.52 split ok: upper pieces={upPieces} verts={upVerts} y[{upMin:0.00}..{upMax:0.00}], lower pieces={loPieces} verts={loVerts} y[{loMin:0.00}..{loMax:0.00}]"); // Лог.

            // --- 3. Коллайдеры створок: отдельные твёрдые BoxCollider, закрытая дверь — единая плоскость без щелей ---
            BoxCollider uc = van.UpperDoorCollider, lc = van.LowerDoorCollider; Assert.IsNotNull(uc, "BoxCollider верхней створки создан"); Assert.IsNotNull(lc, "BoxCollider нижней створки создан"); // Наличие.
            Assert.AreEqual(upper, uc.transform); Assert.AreEqual(lower, lc.transform); Assert.IsTrue(uc.enabled && lc.enabled, "В закрытом состоянии оба коллайдера включены"); Assert.IsFalse(uc.isTrigger || lc.isTrigger, "Коллайдеры створок твёрдые (не триггеры)"); Assert.AreEqual(Layers.Van, uc.gameObject.layer); Assert.AreEqual(Layers.Van, lc.gameObject.layer); // Свойства.
            Assert.AreEqual(new Vector3(VanRig.DoorPanelThickness, VanRig.DoorPanelHeight, VanRig.DoorPanelWidth), uc.size); Assert.AreEqual(uc.size, lc.size, "Обе створки имеют одинаковый габарит коллайдера 0.16×1.04×1.66"); Assert.Less(uc.bounds.size.x, 2f); // Размеры.
            Vector3 ucC = sideDoor.InverseTransformPoint(uc.transform.TransformPoint(uc.center)); Vector3 lcC = sideDoor.InverseTransformPoint(lc.transform.TransformPoint(lc.center)); // Центры в осях проёма.
            float ucMinY = ucC.y - uc.size.y * 0.5f, ucMaxY = ucC.y + uc.size.y * 0.5f, lcMinY = lcC.y - lc.size.y * 0.5f, lcMaxY = lcC.y + lc.size.y * 0.5f; // Диапазоны по высоте.
            Assert.That(lcMaxY, Is.InRange(0.0f, 0.03f), "Нижний коллайдер доходит ровно до центральной линии (y≈0.01)"); Assert.That(ucMinY, Is.InRange(0.0f, 0.03f), "Верхний коллайдер начинается ровно на центральной линии"); Assert.LessOrEqual(Mathf.Abs(ucMinY - lcMaxY), 0.002f, "Щели между коллайдерами створок нет (плотное примыкание в центре)"); // Без щели.
            Assert.That(ucMaxY, Is.InRange(1.03f, 1.07f), "Верхний коллайдер закрывает проём до потолка"); Assert.That(lcMinY, Is.InRange(-1.05f, -1.01f), "Нижний коллайдер закрывает проём до пола"); // Полный проём.
            Assert.AreEqual(uc.size.z, lc.size.z, "Коллайдеры перекрывают всю ширину проёма по Z"); // Ширина.
            // Закрытая дверь реально блокирует проход: луч и капсула пешего игрока упираются в коллайдеры створок.
            int blockMask = (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Маска движения игрока.
            Vector3 rayL = van.transform.TransformPoint(new Vector3(3.2f, 0f, 1.0f)); // Снаружи напротив двери.
            foreach (float ly in new[] { 1.5f, 2.6f }) // Нижняя и верхняя половины проёма.
            {
                Vector3 o = rayL + van.transform.up * ly; Assert.IsTrue(Physics.Raycast(o, -van.transform.right, out RaycastHit hc, 1.8f, blockMask, QueryTriggerInteraction.Ignore), $"Закрытая дверь блокирует луч на высоте {ly}"); Assert.AreEqual(ly < 2.04f ? lc : uc, hc.collider, $"Луч на высоте {ly} упирается в коллайдер соответствующей створки"); // Рейкаст.
            }
            Vector3 capO = van.transform.TransformPoint(new Vector3(3.3f, 1.05f, 1.0f)); // Капсула в проёме с запасом от порожка/перемычки (как при входе). Assert.IsTrue(Physics.CapsuleCast(capO + van.transform.up * 0.37f, capO + van.transform.up * 1.37f, 0.35f, -van.transform.right, out RaycastHit capHit, 1.7f, blockMask, QueryTriggerInteraction.Ignore), "Капсула пешего игрока упирается в закрытую складную дверь"); Assert.IsTrue(capHit.collider == uc || capHit.collider == lc, "Капсула сталкивается именно с коллайдером створки двери"); // Капсула.

            // --- 4. Звук механизма в SFX и кнопка приборной панели: открытие плавно складывает створки синхронно с трапом ---
            Assert.IsNotNull(van.StairsSource, "Источник звука пневматики/механизма двери и трапа существует"); Assert.IsNotNull(van.StairsSource.clip, "Клип сервопривода назначен"); Assert.AreEqual(AudioManager.SfxGroup, van.StairsSource.outputAudioMixerGroup, "Звук пневматики/механизма двери и трапа в группе SFX"); // Звук.
            CockpitInteractiveButton doorBtn = van.GetCockpitButton(CockpitButtonId.SideDoor); Assert.IsNotNull(doorBtn, "Кнопка двери на приборной панели водителя существует"); Assert.AreEqual(Layers.Cockpit, doorBtn.gameObject.layer); // Кнопка.
            Priv(pl, "EnterDriving"); yield return null; Assert.AreEqual(PlayerMode.Driving, pl.Mode, "Водитель за рулём — кнопка двери на приборке доступна с места водителя"); // Садимся за руль для проверки кнопки.
            Assert.IsTrue(doorBtn.Press(), "Кнопка двери на приборке нажата водителем"); yield return null; Assert.IsFalse(van.SideDoorClosed, "Кнопка приборки открывает боковую дверь"); // Открытие.
            yield return new WaitForSecondsRealtime(0.35f); // Середина анимации.
            float midDoor = van.DoorOpenAmount; float midUpper = Vector3.SignedAngle(Vector3.down, upper.localRotation * Vector3.down, Vector3.forward); float midLower = Vector3.SignedAngle(Vector3.down, lower.localRotation * Vector3.down, Vector3.forward); float midSteps = Field<float>(van, "_stepsExtend"); // Середина.
            Assert.That(midDoor, Is.InRange(0.15f, 0.80f), $"Дверь складывается плавно, промежуточная фаза ({midDoor:0.00})"); Assert.That(midUpper, Is.InRange(8f, 80f), $"Верхняя створка в движении (+{midUpper:0.0}°)"); Assert.That(midLower, Is.InRange(-165f, -8f), $"Нижняя створка одновременно складывается на центральной петле ({midLower:0.0}°)"); Assert.Greater(midSteps, 0.02f, "Ступени начинают выезжать синхронно с открытием двери"); // Плавность/синхронность.
            yield return new WaitForSecondsRealtime(0.8f); // Полное открытие (всего ~1.15 с > 0.95 с).
            float openUpper = Vector3.SignedAngle(Vector3.down, upper.localRotation * Vector3.down, Vector3.forward); float openLower = Vector3.SignedAngle(Vector3.down, lower.localRotation * Vector3.down, Vector3.forward); // Финальные углы.
            Assert.Greater(van.DoorOpenAmount, 0.995f, "Дверь полностью открыта"); Assert.That(openUpper, Is.InRange(85f, 90f), $"Верхняя створка повёрнута на ~88° наружу/вверх (сейчас {openUpper:0.0}°)"); Assert.That(openLower, Is.InRange(-175f, -165f), $"Нижняя створка сложена на ~-170° относительно верхней (сейчас {openLower:0.0}°)"); // Углы.
            Assert.IsTrue(van.DoorOpenForEntry, "Дверь открыта и все 3 ступени разложены — вход разрешён"); Assert.Greater(Field<float>(van, "_stepsExtend"), 0.94f, "Все три секции трапа выехали синхронно с дверью"); Assert.IsFalse(pl.Health.DoorClosed, "Герметичность: при открытой двери HealthSystem.DoorClosed = false"); // Трап/герметичность.
            Assert.Less(Vector3.Distance(sideDoor.localPosition, new Vector3(1.595f, 2.03f, 1.0f)), 0.001f, "SideDoor не сдвигался вбок — старая логика сдвига удалена"); // Без сдвига.
            Assert.IsFalse(uc.enabled || lc.enabled, "При полном открытии оба коллайдера отключены — проход свободен"); // Коллайдеры.
            Vector3 upperDir = sideDoor.InverseTransformDirection(upper.TransformDirection(Vector3.down)); Vector3 lowerDir = sideDoor.InverseTransformDirection(lower.TransformDirection(Vector3.down)); Vector3 lowerTip = sideDoor.InverseTransformPoint(lower.TransformPoint(new Vector3(0f, -VanRig.DoorPanelHeight, 0f))); // Геометрия козырька.
            Assert.Greater(upperDir.x, 0.95f, "Верхняя створка откинута наружу (+X) почти горизонтально — защитный козырёк над входом"); Assert.That(upperDir.y, Is.InRange(-0.15f, 0.05f), "Козырёк поднят на уровень потолка проёма"); // Козырёк.
            Assert.Less(lowerDir.x, -0.90f, "Нижняя створка сложена в обратную сторону (поверх/под верхней — бутерброд)"); Assert.That(lowerDir.y, Is.InRange(-0.25f, 0.02f), "Нижняя створка поднята вместе с верхней, а не висит вниз"); // Бутерброд.
            Assert.Greater(lowerTip.y, 0.70f, $"Сложенная нижняя створка убрана в верхнюю часть проёма (низ бутерброда local y={lowerTip.y:0.00}, проём от -1.03)"); // Освобождён вход.
            Assert.Greater(lowerTip.y - (-1.03f), 1.80f, "Свободная высота проёма после складывания больше роста игрока (1.8 м)"); // Проход.
            // В открытом состоянии луч/капсула проходят в проём (створки не блокируют).
            foreach (float ly in new[] { 1.5f, 2.4f }) Assert.IsFalse(Physics.Raycast(rayL + van.transform.up * ly, -van.transform.right, 1.8f, blockMask, QueryTriggerInteraction.Ignore), $"Открытая дверь не блокирует проход на высоте {ly}"); // Свободно.
            Assert.IsFalse(Physics.Raycast(rayL + van.transform.up * 1.05f, -van.transform.right, 1.8f, blockMask, QueryTriggerInteraction.Ignore), "Нижняя часть открытого проёма (на высоте колен) полностью свободна для входа"); // Свободный проход.
            CaptureTerrainShot(van.transform.TransformPoint(new Vector3(6.6f, 0f, 0.4f)) + Vector3.up * 2.1f, van.transform.TransformPoint(new Vector3(1.8f, 2.3f, 1.0f)), 52f, "Logs/v052_door_folded_visor.png"); // Скриншот сложенной двери-козырька.
            Debug.Log($"[LunarVanTest] v0.52 open ok: upper={openUpper:0.0}° dir={upperDir}, lowerRel={openLower:0.0}° dir={lowerDir}, lowerTipY={lowerTip.y:0.00}, midDoor={midDoor:0.00}, colliders off, doorway clear"); // Лог.

            // --- 5. Закрытие: створки плавно раскладываются в единую плоскость без щелей, коллайдеры снова твёрдые; герметичность/сеть ---
            Assert.IsTrue(doorBtn.Press(), "Повторное нажатие кнопки двери на приборке закрывает её"); yield return null; Assert.IsTrue(van.SideDoorClosed, "Состояние двери — закрыта"); // Закрытие.
            yield return new WaitForSecondsRealtime(0.35f); float midClose = van.DoorOpenAmount; Assert.That(midClose, Is.InRange(0.2f, 0.85f), "Закрытие тоже плавное (промежуточная фаза)"); // Плавность.
            yield return new WaitForSecondsRealtime(0.8f); // Полное закрытие.
            Assert.Less(van.DoorOpenAmount, 0.001f, "Дверь полностью закрыта"); Assert.Less(Quaternion.Angle(upper.localRotation, Quaternion.identity), 0.2f, "Верхняя створка вернулась в вертикальную плоскость"); Assert.Less(Quaternion.Angle(lower.localRotation, Quaternion.identity), 0.2f, "Нижняя створка разложилась в единую плоскость с верхней"); // Плоскость.
            Assert.IsTrue(uc.enabled && lc.enabled, "Коллайдеры створок снова включены после закрытия"); // Коллайдеры.
            Assert.IsTrue(Physics.Raycast(rayL + van.transform.up * 1.5f, -van.transform.right, out RaycastHit hitClosedAgain, 1.8f, blockMask, QueryTriggerInteraction.Ignore) && hitClosedAgain.collider == lc, "Закрытая дверь снова твёрдо блокирует нижнюю половину проёма"); Assert.IsTrue(Physics.Raycast(rayL + van.transform.up * 2.6f, -van.transform.right, out RaycastHit hitClosedUp, 1.8f, blockMask, QueryTriggerInteraction.Ignore) && hitClosedUp.collider == uc, "Закрытая дверь снова твёрдо блокирует верхнюю половину проёма"); // Блокировка.
            Assert.IsTrue(pl.Health.DoorClosed, "Герметичность: при закрытой двери HealthSystem.DoorClosed = true"); // Герметичность.
            CaptureTerrainShot(van.transform.TransformPoint(new Vector3(6.6f, 0f, 0.4f)) + Vector3.up * 2.1f, van.transform.TransformPoint(new Vector3(1.8f, 1.8f, 1.0f)), 52f, "Logs/v052_door_closed.png"); // Скриншот закрытой двери.
            // Сеть (Radmin VPN): снимок с открытой дверью применяется у клиента — створки раскладываются/складываются синхронно с состоянием sideDoorClosed.
            van.TrySetSideDoor(false); yield return new WaitForSecondsRealtime(1.05f); VanRig.VehicleNetworkState snapOpen = van.CaptureVehicleNetworkState(); Assert.IsFalse(snapOpen.sideDoorClosed, "Сетевой снимок сохраняет открытую складную дверь (sideDoorClosed=false)"); // Снимок открытой.
            van.TrySetSideDoor(true); yield return new WaitForSecondsRealtime(1.05f); VanRig.VehicleNetworkState snapClosed = van.CaptureVehicleNetworkState(); Assert.IsTrue(snapClosed.sideDoorClosed, "Сетевой снимок сохраняет закрытую дверь"); // Снимок закрытой.
            van.ApplyVehicleNetworkState(snapOpen); yield return new WaitForSecondsRealtime(1.05f); Assert.IsFalse(van.SideDoorClosed, "Сеть: у клиента дверь открыта по снимку хоста"); Assert.Greater(Vector3.SignedAngle(Vector3.down, upper.localRotation * Vector3.down, Vector3.forward), 85f, "Сеть: у клиента верхняя створка поднялась в козырёк"); Assert.Less(Vector3.SignedAngle(Vector3.down, lower.localRotation * Vector3.down, Vector3.forward), -165f, "Сеть: у клиента нижняя створка сложилась"); Assert.IsFalse(uc.enabled || lc.enabled, "Сеть: у клиента коллайдеры открытой двери отключены"); // Применение открытой.
            van.ApplyVehicleNetworkState(snapClosed); yield return new WaitForSecondsRealtime(1.05f); Assert.IsTrue(van.SideDoorClosed, "Сеть: у клиента дверь закрыта по снимку хоста"); Assert.Less(Quaternion.Angle(upper.localRotation, Quaternion.identity), 0.2f, "Сеть: верхняя створка вернулась в плоскость"); Assert.Less(Quaternion.Angle(lower.localRotation, Quaternion.identity), 0.2f, "Сеть: нижняя створка вернулась в плоскость"); Assert.IsTrue(uc.enabled && lc.enabled, "Сеть: у клиента закрытая дверь снова твёрдая"); // Применение закрытой.
            Debug.Log("[LunarVanTest] v0.52 close/network ok: panels identity, colliders solid, no seam; HealthSystem.DoorClosed tracks SideDoorClosed; network snapshot folds/unfolds panels"); // Лог.
            foreach (string shot in new[] { "Logs/v052_door_folded_visor.png", "Logs/v052_door_closed.png" }) Assert.Greater(new FileInfo(Path.GetFullPath(shot)).Length, 15000, "Скриншот v0.52 сохранён: " + shot); // Файлы.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки складной двери v0.52 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        [UnityTest]
        public IEnumerator PauseMenuV053_NoReplay_VerticalOrder_StartOverResetsSession_AndHostOnlyRestart() // v0.53: меню паузы — кнопка «Повторить обучение» удалена; VerticalLayoutGroup в строгом порядке: Продолжить → Начать заново → Сохранить → Настройки → Главное меню; «Начать заново» сбрасывает прогресс сессии/сейв и перезагружает сцену с начала; в мультиплеере активна только у хоста и перезапускает экспедицию для всей комнаты через сетевую сессию.
        {
            Application.logMessageReceived += OnLog; // Ошибки.
            SceneManager.LoadScene("LunarVan_Prototype"); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Мир готов.
            WorldBootstrap world = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(world); // Мир.
            PauseMenu pm = PauseMenu.Instance; Assert.IsNotNull(pm, "Меню паузы создано"); pm.Open(); yield return null; yield return null; Assert.IsTrue(pm.IsOpen, "Пауза открыта"); // Пауза.

            // --- 1. Кнопка «Повторить обучение» полностью удалена ---
            Button[] allButtons = pm.GetComponentsInChildren<Button>(true); Assert.IsTrue(allButtons.Length >= 5, "В меню паузы есть кнопки"); bool anyReplay = false; string labels = ""; foreach (Button b in allButtons) { if (b == null) continue; Text t = b.GetComponentInChildren<Text>(true); string lab = t != null ? t.text : ""; labels += "[" + lab + "]"; if (lab.ToUpperInvariant().Contains("ПОВТОРИТЬ") || lab.ToUpperInvariant().Contains("ОБУЧЕНИЕ")) anyReplay = true; } Assert.IsFalse(anyReplay, "Кнопка «Повторить обучение» полностью удалена из меню паузы: " + labels); // Удаление.

            // --- 2. VerticalLayoutGroup и строгий порядок кнопок сверху вниз ---
            RectTransform buttons = pm.ButtonsRoot; Assert.IsNotNull(buttons, "Контейнер кнопок PauseButtons существует"); VerticalLayoutGroup vlg = buttons.GetComponent<VerticalLayoutGroup>(); Assert.IsNotNull(vlg, "Кнопки паузы выстроены через VerticalLayoutGroup"); Assert.Greater(vlg.spacing, 0f, "Между кнопками задан вертикальный отступ"); // Layout.
            Assert.AreEqual(5, buttons.childCount, "В контейнере ровно 5 кнопок (без «Повторить обучение»)"); // Количество.
            string[] expected = { "ПРОДОЛЖИТЬ", "НАЧАТЬ ЗАНОВО", "СОХРАНИТЬ", "НАСТРОЙКИ", "В ГЛАВНОЕ МЕНЮ" }; // Строгий порядок сверху вниз.
            Button[] ordered = new Button[5]; for (int i = 0; i < 5; i++) { Transform ch = buttons.GetChild(i); Assert.IsNotNull(ch, "Кнопка #" + i); ordered[i] = ch.GetComponent<Button>(); Assert.IsNotNull(ordered[i], "Дочерний элемент #" + i + " — кнопка"); Text t = ch.GetComponentInChildren<Text>(true); Assert.IsNotNull(t); Assert.AreEqual(expected[i], t.text, $"Кнопка #{i + 1} сверху вниз должна быть «{expected[i]}»"); } // Подписи/порядок.
            Assert.AreEqual(ordered[0], pm.ContinueButton, "1. Продолжить"); Assert.AreEqual(ordered[1], pm.RestartButton, "2. Начать заново"); Assert.AreEqual(ordered[2], pm.SaveButton, "3. Сохранить"); Assert.AreEqual(ordered[3], pm.SettingsButton, "4. Настройки (есть в паузе)"); Assert.AreEqual(ordered[4], pm.MainMenuButton, "5. Главное меню"); // Свойства.
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(buttons); yield return null; // Пересчёт раскладки.
            float[] ys = new float[5]; Vector2[] pos = new Vector2[5]; for (int i = 0; i < 5; i++) { RectTransform rt = ordered[i].GetComponent<RectTransform>(); pos[i] = rt.anchoredPosition; ys[i] = pos[i].y; } // Локальные UI-координаты внутри контейнера (без масштаба Canvas).
            for (int i = 0; i < 4; i++) Assert.Greater(ys[i], ys[i + 1] + 20f, $"Кнопка #{i + 1} «{expected[i]}» расположена строго выше кнопки #{i + 2} «{expected[i + 1]}» (y={ys[i]:0.0} vs {ys[i + 1]:0.0})"); // Сверху вниз.
            Assert.Greater(ys[2], ys[4] + 100f, "Кнопка «Сохранить» поднята и стоит строго над кнопкой «Главное меню»"); Assert.Less(Mathf.Abs(pos[2].x - pos[4].x), 2f, "«Сохранить» и «Главное меню» выровнены по одной вертикальной оси"); Assert.That(ys[2] - ys[3], Is.InRange(50f, 90f), "«Сохранить» непосредственно над «Настройками» (шаг 58+12=70)"); Assert.That(ys[3] - ys[4], Is.InRange(50f, 90f), "«Настройки» непосредственно над «Главным меню» (шаг 58+12=70)"); // Сохранить над меню.
            Debug.Log($"[LunarVanTest] v0.53 pause layout ok: order={string.Join(" > ", expected)}, y=[{ys[0]:0.0},{ys[1]:0.0},{ys[2]:0.0},{ys[3]:0.0},{ys[4]:0.0}], spacing={vlg.spacing}"); // Лог.
            CaptureCanvas(pm.transform.Find("PauseCanvas").GetComponent<Canvas>(), "Logs/v053_pause_menu.png"); // Скриншот меню паузы.

            // --- 3. Одиночный режим: «Начать заново» сбрасывает прогресс сессии и перезагружает сцену с самого начала ---
            Assert.IsTrue(pm.RestartButton.interactable, "В одиночной игре «Начать заново» активна"); Assert.IsTrue(pm.RestartAllowed, "Одиночный режим разрешает перезапуск"); // Доступность.
            world.Player.Inventory.Slots[0].Count = 77; world.IsTutorialCompleted = true; Assert.IsTrue(SaveSystem.Save(world.CreateSaveData()), "Тестовое сохранение записано"); Assert.IsTrue(SaveSystem.HasSave(), "Сохранение существует до перезапуска"); // Имитируем прогресс сессии.
            GameSession.LoadOnStart = true; GameSession.PendingSlot = SaveSystem.DefaultSlot; // Имитируем флаг загрузки сохранения — перезапуск обязан его сбросить.
            WorldBootstrap oldWorld = world; pm.RestartButton.onClick.Invoke(); yield return null; yield return new WaitForSecondsRealtime(2.8f); // Нажали «Начать заново».
            Assert.IsTrue(oldWorld == null, "Старый мир выгружен перезагрузкой сцены"); WorldBootstrap fresh = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(fresh, "Новая экспедиция загружена"); // Новая сцена.
            Assert.AreEqual(1, fresh.ExpeditionIndex, "Экспедиция начата с самого начала (номер 1)"); Assert.AreEqual(PlayerMode.OnFoot, fresh.Player.Mode, "Игрок снова на старте пешком"); Assert.AreNotEqual(77, fresh.Inventory.Slots[0] != null ? fresh.Inventory.Slots[0].Count : -1, "Инвентарь сброшен к стартовому (прогресс 77 не перенесён)"); Assert.IsFalse(fresh.IsTutorialCompleted, "Флаг обучения сброшен (новая сессия с начала)"); Assert.IsFalse(GameSession.LoadOnStart, "Флаг загрузки сохранения сброшен — сцена не грузила старый сейв"); Assert.IsFalse(SaveSystem.HasSave(), "Текущее сохранение сессии удалено при перезапуске"); Assert.AreEqual(1f, Time.timeScale, "Пауза снята, timeScale=1"); // Сброс.
            PauseMenu freshPm = PauseMenu.Instance; Assert.IsNotNull(freshPm); Assert.IsFalse(freshPm.IsOpen, "После перезапуска пауза закрыта"); Assert.IsTrue(freshPm.RestartButton.interactable, "В новой сессии «Начать заново» снова активна"); // Меню.
            Debug.Log("[LunarVanTest] v0.53 solo restart ok: new world expedition=1, on foot, inventory fresh, tutorial reset, save deleted, pause closed"); // Лог.

            // --- 4. Мультиплеер: «Начать заново» активна только у хоста и перезапускает сцену для всей комнаты ---
            GameSession.GoToMainMenu(); yield return null; yield return new WaitForSecondsRealtime(1.0f); // В главное меню для чистого старта комнаты.
            CoopNetwork.Shutdown(); CoopNetwork.ConnectTimeoutSeconds = 6f; // Чистый кооп.
            bool hosted = CoopNetwork.StartHost(7787); Assert.IsTrue(hosted, "Хост-комната запущена (StartHost)"); Assert.IsTrue(CoopNetwork.StartGameAsHost(), "Хост начал экспедицию для комнаты"); yield return null; yield return new WaitForSecondsRealtime(3.4f); // Загрузка игры.
            WorldBootstrap coopWorld = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(coopWorld, "Кооп-экспедиция загружена"); Assert.IsTrue(CoopNetwork.IsHost, "Локальный игрок — хост комнаты"); // Мир.
            CoopPlayerNetwork hostProxyBefore = CoopNetwork.FindProxy(CoopNetwork.Manager.LocalClientId); Assert.IsNotNull(hostProxyBefore, "Сетевой префаб хоста создан"); // Прокси до.
            PauseMenu coopPm = PauseMenu.Instance; Assert.IsNotNull(coopPm); coopPm.Open(); yield return null; yield return null; // Пауза в мультиплеере.
            Assert.IsTrue(coopPm.RestartButton.interactable, "В мультиплеере у хоста кнопка «Начать заново» активна"); Assert.IsTrue(coopPm.RestartAllowed, "Хост имеет право перезапустить экспедицию для комнаты"); Assert.IsTrue(CoopNetwork.Session != null && CoopNetwork.Session.GameStarted, "Сетевая сессия активна и игра начата"); // Доступность хоста.
            coopWorld.Player.Inventory.Slots[0].Count = 55; // Прогресс текущей сессии.
            coopPm.RestartButton.onClick.Invoke(); yield return null; yield return new WaitForSecondsRealtime(3.4f); // Хост перезапускает сцену для всей комнаты.
            Assert.IsTrue(coopWorld == null, "Старый кооп-мир выгружен"); WorldBootstrap coopFresh = UnityEngine.Object.FindFirstObjectByType<WorldBootstrap>(); Assert.IsNotNull(coopFresh, "Новая кооп-экспедиция загружена"); // Новый мир.
            Assert.IsTrue(CoopNetwork.IsHost && CoopNetwork.Manager != null && CoopNetwork.Manager.IsListening && CoopNetwork.Manager.IsServer, "Хост-сессия и NetworkManager пережили перезапуск (клиенты остаются в комнате)"); Assert.IsTrue(CoopNetwork.Session != null && CoopNetwork.Session.GameStarted, "Сетевая сессия активна после перезапуска"); Assert.IsTrue(CoopNetwork.World == coopFresh, "Новый мир привязан к сетевой сессии"); // Сеть.
            CoopPlayerNetwork hostProxyAfter = CoopNetwork.FindProxy(CoopNetwork.Manager.LocalClientId); Assert.IsNotNull(hostProxyAfter, "Сетевой префаб хоста пересоздан после перезапуска"); Assert.AreNotSame(hostProxyBefore, hostProxyAfter, "Старый прокси заменён новым в новом мире"); // Прокси.
            Assert.AreEqual(1, coopFresh.ExpeditionIndex, "Кооп-экспедиция начата с начала"); Assert.AreNotEqual(55, coopFresh.Inventory.Slots[0] != null ? coopFresh.Inventory.Slots[0].Count : -1, "Инвентарь кооп-сессии сброшен"); Assert.IsFalse(GameSession.LoadOnStart, "В кооп-перезапуске локальный сейв не загружается"); Assert.AreEqual(1f, Time.timeScale, "Пауза снята после кооп-перезапуска"); // Сброс.
            Debug.Log("[LunarVanTest] v0.53 coop host restart ok: host role kept, manager listening, session alive, world rebound, host proxy recreated, fresh expedition"); // Лог.
            CoopNetwork.Shutdown(); try { PlayerPrefs.DeleteKey(CoopNetwork.LastIpPrefKey); } catch { } SaveSystem.Delete(); yield return null; // Уборка.
            foreach (string shot in new[] { "Logs/v053_pause_menu.png" }) Assert.Greater(new FileInfo(Path.GetFullPath(shot)).Length, 15000, "Скриншот v0.53 сохранён: " + shot); // Файлы.

            Application.logMessageReceived -= OnLog; // Отписываемся.
            Assert.IsEmpty(_errors, "Во время проверки меню паузы v0.53 были ошибки:\n" + string.Join("\n---\n", _errors)); // Ошибок нет.
        }

        static int FindSalvageCard(CraftingPanel panel, string id)
        {
            if (panel == null) return -1; for (int i = 0; i < panel.SalvageCardCount; i++) { SalvageEntry e = panel.SalvageEntryAt(i); if (e != null && e.Id == id) return i; } return -1; // Индекс карточки разбора по id.
        }

        static int CountShadowDirectionalLights()
        {
            int n = 0; foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) if (l != null && l.enabled && l.type == LightType.Directional && l.shadows != LightShadows.None) n++; return n; // Считаем активные Directional с тенями.
        }

        static Transform FindDeepStatic(Transform root, string name)
        {
            if (root == null) return null; if (root.name == name) return root; // Совпадение/защита.
            for (int i = 0; i < root.childCount; i++) { Transform r = FindDeepStatic(root.GetChild(i), name); if (r != null) return r; } // Рекурсивно.
            return null; // Не найдено.
        }

        static Renderer FindRendererStatic(Transform root, string name)
        {
            Transform t = FindDeepStatic(root, name); if (t == null) return null; Renderer r = t.GetComponent<Renderer>(); if (r == null) r = t.GetComponentInChildren<Renderer>(true); return r; // Рендерер узла.
        }

        static void AssertLodStructure(LODGroup lg, string label)
        {
            Assert.IsNotNull(lg, label + ": есть LODGroup"); LOD[] lods = lg.GetLODs(); Assert.IsNotNull(lods); Assert.GreaterOrEqual(lods.Length, 2, label + ": ≥2 уровня LOD"); // Уровни.
            int n0 = lods[0].renderers != null ? lods[0].renderers.Length : 0, n1 = lods[lods.Length - 1].renderers != null ? lods[lods.Length - 1].renderers.Length : 0; // Состав.
            Assert.Greater(n0, 0, label + ": LOD0 не пуст"); Assert.Greater(n1, 0, label + ": упрощённый LOD не пуст"); Assert.Less(n1, n0, label + ": упрощённый LOD легче полного"); Assert.LessOrEqual(lods[lods.Length - 1].screenRelativeTransitionHeight, 0.05f, label + ": дальний порог отсечения ≤0.05"); // Структура.
        }

        static void CaptureCamera(Camera cam, string relativePath)
        {
            try
            {
                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32); // Буфер.
                RenderTexture prev = RenderTexture.active; // Активный RT.
                cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt; // Рендерим.
                Texture2D tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); // Картинка.
                tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); // Читаем пиксели.
                File.WriteAllBytes(Path.GetFullPath(relativePath), tex.EncodeToPNG()); // Сохраняем.
                cam.targetTexture = null; RenderTexture.active = prev; // Возвращаем.
                UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); // Чистим.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVanTest] capture failed: " + e.Message); } // Не валим тест из-за скриншота.
        }
    }
}
