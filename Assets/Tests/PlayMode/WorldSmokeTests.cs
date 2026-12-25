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
using UnityEngine.UI; // Image.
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
            int colliders = UnityEngine.Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None).Length; // Коллайдеры рельефа.
            Assert.GreaterOrEqual(colliders, 1, "Нет коллайдеров рельефа рядом со стартом"); // Хотя бы один чанк с коллайдером.
            Debug.Log($"[LunarVanTest] world ok: colliders={colliders}, player={world.Player.Mode}, van pos={world.Van.transform.position}"); // Диагностика.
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
            Vector3 pup = (pp - world.Planet.Center).normalized; // Нормаль под игроком.
            float playerR = Vector3.Distance(pp, world.Planet.Center); // Радиус от центра.
            float surfaceR = world.Planet.SurfaceHeight(pup); // Аналитическая высота поверхности.
            Assert.Less(Mathf.Abs(playerR - surfaceR), 3f, "Игрок провалился сквозь рельеф или улетел, стоя на месте"); // Не провалился.
            Assert.Less(world.Van.SpeedMps, 0.6f, "Фургон продолжает прыгать/двигаться на старте"); // Фургон стоит.
            Debug.Log($"[LunarVanTest] stability ok: player delta={playerR - surfaceR:0.00} m, van speed={world.Van.SpeedMps:0.00} m/s"); // Лог.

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

            // --- Проверка ходьбы/прыжка: симулируем клавиши через Input System и убеждаемся, что игрок не провалился ---
            Keyboard testKb = InputSystem.AddDevice<Keyboard>(); // Тестовая клавиатура.
            yield return null; // Кадр на регистрацию устройства.
            Vector3 moveStart = world.Player.transform.position; // Старт.
            InputSystem.QueueStateEvent(testKb, new KeyboardState(Key.W, Key.LeftShift)); // Идём вперёд бегом.
            yield return new WaitForSecondsRealtime(1.0f); // Секунда движения.
            InputSystem.QueueStateEvent(testKb, new KeyboardState(Key.W, Key.Space)); // Прыжок на ходу.
            yield return new WaitForSecondsRealtime(0.2f); // В воздухе.
            InputSystem.QueueStateEvent(testKb, new KeyboardState(Key.S)); // Назад.
            yield return new WaitForSecondsRealtime(0.8f); // Приземление/движение.
            InputSystem.QueueStateEvent(testKb, new KeyboardState()); // Отпускаем всё.
            yield return new WaitForSecondsRealtime(2.2f); // Стоим после прыжка.
            InputSystem.RemoveDevice(testKb); // Убираем тестовую клавиатуру.
            Vector3 moveEnd = world.Player.transform.position; // Финиш.
            Vector3 moveUp = (moveEnd - world.Planet.Center).normalized; // Нормаль.
            float moveR = Vector3.Distance(moveEnd, world.Planet.Center); // Радиус.
            float moveSurface = world.Planet.SurfaceHeight(moveUp); // Поверхность.
            float moved = Vector3.Distance(moveStart, moveEnd); // Пройденный путь.
            Debug.Log($"[LunarVanTest] move+jump ok: moved={moved:0.0} m, player delta={moveR - moveSurface:0.00} m, mode={world.Player.Mode}"); // Лог.
            Assert.Less(Mathf.Abs(moveR - moveSurface), 3.5f, "После ходьбы/прыжка игрок провалился под рельеф"); // Не провалился.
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

        // Рендерит камеру в PNG через RenderTexture (работает в batchmode без Game view).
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
