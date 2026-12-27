# Разбор кода прототипа «Лунный фургон» v0.3

Это путеводитель по всем скриптам прототипа. В самих `.cs`-файлах **каждая значимая строка уже снабжена комментарием на русском** — здесь мы идём по файлам и методам и объясняем, что происходит и зачем.

> Важно: сначала прочитай этот файл, затем открывай скрипты в Unity/VS Code и читай комментарии рядом с каждой строкой. Такой формат выбран, чтобы не дублировать 3000+ строк кода в одном документе.

---

## 0. Мини-словарь C# для чтения кода

| Запись | Что значит |
|---|---|
| `public` / `private` | Доступно всем / только внутри класса. |
| `static` | Принадлежит классу, а не конкретному объекту (можно вызывать без `new`). |
| `void` | Метод ничего не возвращает. |
| `return;` | Выйти из метода сейчас. |
| `new` | Создать объект/компонент. |
| `GetComponent<T>()` | Найти компонент `T` на этом объекте. |
| `AddComponent<T>()` | Добавить компонент `T` на объект. |
| `transform` | Позиция/поворот/масштаб объекта в сцене. |
| `Vector3` | Точка или направление в 3D (x, y, z). |
| `Quaternion` | Поворот в 3D. |
| `Mathf.Lerp(a,b,t)` | Линейная интерполяция от `a` к `b` по `t∈[0..1]`. |
| `Mathf.Clamp01(x)` | Обрезать число в диапазон [0..1]. |
| `Update()` | Вызывается каждый кадр (ввод, анимации, камера). |
| `FixedUpdate()` | Вызывается с фиксированным шагом физики (силы, импульсы). |
| `LateUpdate()` | Вызывается после физики (визуал колёс, камеры). |
| `IEnumerator` + `yield return` | Корутина: выполняется по кадрам, можно ждать (`WaitForSecondsRealtime`, `null`, другую корутину). |
| `Time.deltaTime` | Время с прошлого кадра (для плавности). |
| `Time.unscaledDeltaTime` | То же, но не зависит от `Time.timeScale` (нужно для UI/затемнения). |
| `LayerMask` / `1 << Layers.Terrain` | Битовая маска слоёв: «искать только на слое Terrain». |
| `out var hit` | Переменная, куда `Raycast` положит результат попадания. |
| `??` / `?.` | Если null — подставить значение / не вызывать метод у null. |
| `[MenuItem(...)]` | Пункт меню редактора Unity. |
| `[UnityTest]` | Тест, который может ждать кадры/секунды. |

---

## 1. Порядок чтения

1. `LunarMath.cs` — математика, без неё ничего не понятно.
2. `RuntimeKit.cs` — как создаются материалы, примитивы, UI и подключаются модели Kenney.
3. `PlanetTerrain.cs` — рельеф, маршрут, чанки.
4. `Inventory.cs` — данные инвентаря.
5. `WorldBootstrap.cs` — сборка всего мира и сценарий перелёта.
6. `PlayerRig.cs` — игрок и его состояния.
7. `VanRig.cs` — фургон, физика, салон, камера, зеркала.
8. `RadioSynth.cs` — звук радио.
9. `GameUI.cs` — интерфейс.
10. `PrototypeSetup.cs` и `WorldSmokeTests.cs` — редакторная обвязка и тесты.

---

## 2. `LunarMath.cs` — математика

**Зачем:** на сфере «верх» в каждой точке свой, а рельеф и расстановка объектов должны быть детерминированными.

- `Up(pos, center)` — `(pos - center).normalized`: направление от центра планеты к точке. Это локальная вертикаль.
- `Tangent(v, up)` — убирает из вектора составляющую вдоль `up`: получается вектор в касательной плоскости (по поверхности).
- `OnSphere(center, dir, radius)` — `center + dir * radius`.
- `Hash01(x, y, z, seed)` — детерминированное «случайное» число [0..1] из координат и сида. Одинаковый вход → одинаковый результат на всех запусках.
- `Smooth(edge0, edge1, x)` — сглаженная ступенька 0→1. Используется для плавного перехода «дорога → обочина → дикий рельеф».
- `ValueNoise(p, seed)` — трилинейный value-noise: 8 случайных значений в углах ячейки, плавно смешиваются по X, Y, Z.
- `Fbm(...)` — сумма нескольких октав шума (крупный рельеф + средние детали + мелочь).
- `Damp(current, target, lambda, dt)` — экспоненциальное сглаживание: значение плавно «догоняет» цель, не зависит от FPS. Используется для руля, газа, двери, камеры.
- `Next`, `Next01`, `RandomDirection` — генератор xorshift для кратеров, камней и т. п.
- `GoldenAngle` — зарезервированная константа для равномерного разброса по сфере (в текущей сборке не используется).

---

## 3. `RuntimeKit.cs` — материалы и объекты

- `LitShader()` — ищет шейдер `Universal Render Pipeline/Lit` (URP).
- `Lit(key, color, metallic, smoothness, emission)` — создаёт (или берёт из кэша `MatCache`) URP-материал. Если передан `emission`, включает ключ `_EMISSION` и задаёт цвет свечения. Ключ кэша — имя материала; два одинаковых ключа дадут один и тот же материал.
- `KenneyWheelMaterial()` — материал с палитрой `colormap` из Car Kit (в текущей сборке колёса процедурные, метод оставлен для следующих шагов).
- `Primitive(...)` — создаёт стандартный примитив Unity (`Cube`, `Sphere`, `Cylinder`, `Quad`), ставит родителя, локальные позицию/масштаб/поворот, назначает материал, при необходимости удаляет коллайдер (`collider=false`) и рекурсивно ставит слой.
- `SetLayer(go, layer)` — рекурсивно назначает слой объекту и детям.
- `Empty`, `Child` — создать пустой объект/дочерний трансформ.
- `MeshObject` — создать объект с готовым `Mesh` (используется для дороги).
- `Kenney(folder, model, parent, pos, scale, rot, wheel)` — грузит FBX из `Resources/Prototype/Kenney/...`, инстанцирует, проходит по всем `Renderer` и заменяет материалы на URP-совместимые.
- `RemapKenneyMaterial(source)` — если у исходного материала есть явный цвет (не серый), сохраняет его; иначе выбирает цвет из палитры по имени/хэшу. Так модели Kenney выглядят ярко и не розовеют в URP.
- `StableHash(s)` — строковый хэш для стабильного выбора цвета.
- `UiPanel(...)` — создать `RectTransform + Image` с якорями, позицией и размером.
- `UiText(...)` — создать `RectTransform + Text`, задать шрифт, размер, цвет, выравнивание, отступы, перенос строк и опциональную тень.

**Как это читать:** например, `RuntimeKit.Primitive(PrimitiveType.Cube, "Roof", visual, new Vector3(0,1.84f,-0.14f), new Vector3(1.96f,0.08f,4.5f), body, Layers.Van, false)` означает: «создай куб с именем Roof, сделай его дочерним `visual`, поставь в локальную точку (0;1.84;−0.14), растяни до (1.96;0.08;4.5), покрась материалом `body`, положи на слой `Van` и удали коллайдер».

---

## 4. `PlanetTerrain.cs` — планета, рельеф, маршрут, чанки

### 4.1. Поля и конструктор
- `Radius = 2400` — радиус Луны из ТЗ.
- `ChunksPerFace = 24`, `BaseResolution = 32` — 24×24 чанков на грань куба, 32×32 квада на чанк в LOD0.
- `Lod0Radius = 230`, `Lod1Radius = 390`, `ActiveRadius = 580` — зоны детализации.
- Конструктор: создаёт `PlanetChunks`, вызывает `GenerateCraters()` и `BuildRoute()`.

### 4.2. `GenerateCraters()`
Создаёт 28 кратеров: случайное направление на сфере, радиус 18–90 м, глубина 12–24% радиуса.

### 4.3. `BaseRadius(dir)`
1. Нормирует направление.
2. Считает три шума: `macro` (5 октав, ±75 м), `ridge` (хребты через `1 - |2*fbm-1|`, ±21 м), `detail` (±5 м).
3. Для каждого кратера: если угол между `dir` и центром кратера мал, вычисляет расстояние по дуге; внутри радиуса вычитает чашу (`bowl`) и добавляет гауссов вал (`rim`).
4. Возвращает `Radius + height` — расстояние от центра планеты.

### 4.4. `BuildRoute()`
- Старт: `p = (0.45, 0.22, 0.86).normalized` — та же точка в `WorldBootstrap.PlanetStartDir()`.
- Строит касательную `t` к сфере.
- `count = ceil(RouteLength / 4) + 1`; шаг 4 м.
- На каждом шаге:
  - сохраняет направление и базовую высоту;
  - считает `yaw` (плавные S-повороты) из синусов;
  - переносит точку по геодезической: `p' = p cos a + t sin a`;
  - параллельно переносит касательную `t' = -p sin a + t cos a`;
  - поворачивает `t'` вокруг новой нормали на `yaw` — получается изгиб маршрута.
- В конце сглаживает высоты дороги окном ±3 точки (7 соседей), чтобы полотно не «прыгало».
- Заполняет `RouteDirs`, `RouteRadii`, `RouteArc`, `RouteActualLength`.

### 4.5. `SurfaceHeight(dir)` — итоговая высота
1. `BaseRadius(dir)` — дикий рельеф.
2. `PadWeight` для старта (радиус 10 м, переход до 22 м) — приплюснуть к высоте старта.
3. `PadWeight` для финиша (радиус 14 м, переход до 26 м) — приплюснуть к высоте финиша.
4. Ищет ближайшую точку маршрута. Если угол до неё мал, считает расстояние по дуге; на полосе 4,5 м вес 1, к 12,5 м плавно уходит в 0; `Lerp` к высоте дороги.

### 4.6. `WorldPoint(dir)` / `WorldPointFromWorld(world)`
- Первая: `Center + dir * SurfaceHeight(dir)`.
- Вторая: берёт направление от центра к мировой точке и вызывает первую.

### 4.7. Cube-sphere
- `FaceN/T/B` — шесть граней куба (нормаль, U, V).
- `CubeToSphere(c)` — формула, которая «раздувает» куб в сферу более равномерно, чем простое нормирование.
- `ChunkKey(face, cx, cy)` — упаковка трёх чисел в одно.
- `ChunkCenterDir` — центр чанка в координатах грани → точка на сфере.

### 4.8. Потоковая генерация
- `LodForDistance`: ≤230 м — LOD0 (32 квада + коллайдер), ≤390 — LOD1 (16), ≤580 — LOD2 (8), дальше не нужен.
- `Refresh(focus)`:
  1. Перебирает все 6×24×24 чанка, считает расстояние от среднего радиуса до `focus`, заполняет `_desired`.
  2. Удаляет построенные чанки, которых нет в `_desired` или у которых поменялся LOD (`Object.Destroy(go)`).
  3. Недостающие сортирует по близости. LOD0 строит **синхронно** (чтобы под ногами всегда была земля), LOD1/2 — в очередь `_queue`.
- `UpdateStreaming(focus)`: если фокус сместился >6 м — `Refresh`, затем `ProcessQueue(2)` (два фоновых чанка за кадр).
- `ProcessQueue`: достаёт ключи из очереди, проверяет актуальность и вызывает `BuildChunk`.

### 4.9. `BuildChunk(key, lod)`
1. Восстанавливает `face, cx, cy` из ключа.
2. `res = 32 >> lod` (32/16/8), `side = res+1`.
3. Для каждой вершины сетки: `u,v` → точка на грани куба → `CubeToSphere` → `SurfaceHeight` → высота.
4. Для каждого квада вызывает `AddTriangle` дважды. `AddTriangle` создаёт **три уникальные вершины на треугольник** (плоская заливка, без сглаживания), считает нормаль, при необходимости меняет обход и нормаль, чтобы смотрела наружу.
5. Создаёт `Mesh`, `GameObject` с `MeshFilter` и `MeshRenderer`, цвет — `TerrainMaterial`. При `lod == 0` добавляет `MeshCollider`.
6. `transform.position = pivot` — центр чанка; вершины хранятся локально относительно пивота.

### 4.10. `Destroy()`
Уничтожает контейнер чанков и чистит словари/очередь (вызывается при перелёте).

---

## 5. `Inventory.cs` — предметы и инвентарь

- `ItemStack`: `Id`, `DisplayName`, `Count`, `MaxStack`, `IsResource`.
- `Inventory`: массивы `Slots[20]`, `Quick[5]`, выбранный быстрый слот `SelectedQuick`.
- Конструктор: в быстрый слот 0 кладёт сканер, в 1 — мультитул; в рюкзак — 4 металлолома, 2 льда, 2 доски (каждая доска отдельной ячейкой, `MaxStack=1`).
- `Add(id, name, count, maxStack, isResource)`:
  - если `maxStack > 1`, сначала досыпает в существующие стаки с тем же `Id`;
  - затем занимает пустые ячейки;
  - возвращает остаток, который не поместился (0 — всё влезло).
- `HasAnySpace()` — есть ли пустая ячейка или место в стаке.
- `SelectedQuickItem()` — вернуть предмет из выбранного быстрого слота.

---

## 6. `WorldBootstrap.cs` — сборка мира и сценарий

### 6.1. `Start()`
Создаёт `Inventory`, `GameUI` (Build + Bind), контейнер `Actors`, вызывает `BuildSky()` и `BuildExpedition(startSeed, 1)`.

### 6.2. `BuildSky()`
- Скайбокс `Skybox/Panoramic` с `Resources/Prototype/starfield`.
- `RenderSettings`: без тумана, плоский ambient.
- Базис старта (`sdir`, `sfwd`, `sright`) считается так же, как в `PlanetTerrain.BuildRoute`.
- `sunDir = (sdir*0.50 + sfwd*0.35 + sright*0.60).normalized` — Солнце справа-сверху по курсу, старт освещён.
- Солнце: направленный `Light` (`LookRotation(-sunDir)`), тёплый, мягкие тени; плюс светящийся диск-сфера на 12,5 км.
- Земля: `earthDir = (sdir*0.46 + sfwd*0.55 - sright*0.36).normalized`; сфера радиусом 380 м на 7,6 км; материал URP/Unlit с текстурой `earth_albedo` (NASA Blue Marble); без теней.
- `AddPlanet(...)`: Марс, Юпитер, Сатурн (с кольцом), Венера, Меркурий — цветные шары на 9,8–12,6 км, unlit-подобные через URP Lit, без теней и коллайдеров.
- Earthshine: слабый синий направленный свет со стороны Земли.

### 6.3. `BuildExpedition(seed, index)`
1. Закрывает модалки, уничтожает старый `_worldRoot`, чистит старую планету, создаёт новый `GeneratedWorld`.
2. Выбирает оттенок рельефа по номеру экспедиции (Луна — серый, дальше — лёд/ржавчина/кристалл).
3. Создаёт материалы `_terrainMat`, `_roadMat` и `new PlanetTerrain(...)`.
4. Чистит списки чекпоинтов/предметов, сбрасывает `_lastCheckpoint`.
5. Вызывает по порядку:
   - `BuildRoadAndPads()` — дорога-лента, стартовая/финальная площадки, кольца, стрелка;
   - `BuildStartSiteAndFootprints()` — лендер, флаг, табличка, Kenney-ровер/бочки/контейнер, 16 статичных следов;
   - `BuildCheckpoints()` — 4 маяка + терминал + бак + генератор;
   - `BuildRoadsideBeacons()` — пары вех каждые 36 м;
   - `BuildSatelliteAndCapsule()` — обломок спутника (тип зависит от `index/3`) и капсула;
   - `BuildPickups()` — 9 предметов вдоль дороги (металлолом, лёд, доски, электроника, кристалл, полимеры);
   - `BuildSceneryProps()` — камни Kenney вдоль маршрута и у старта.
6. Считает `_padCenter` и `_padUp` финальной площадки.
7. Ставит фургон на правой обочине в 14 м от старта (`Van.Teleport`, если уже создан, иначе `VanRig.Create`), закрывает дверь, обнуляет `FuelLoaded`.
8. Создаёт/ставит игрока в 8 м от старта (`Player.SpawnAt`), сбрасывает `Player.Van`.
9. `Planet.Refresh(spawnPos)` — синхронно строит чанки вокруг старта.
10. `ActivateCheckpoint(0, true)` — стартовый чекпоинт активен.
11. По `tier = min(2, (index-1)/3)` выбирает одну из трёх записок.
12. Показывает титр «ЭКСПЕДИЦИЯ N · название» и стартовую подсказку.

### 6.4. Вспомогательные методы маршрута
- `RouteIndex(s)` — метры → индекс точки (шаг 4 м).
- `RoadForwardAt(s)` — касательная вперёд по разности соседних направлений.
- `RoadRightAt(s)` — `cross(up, forward)`.
- `OffsetDir(baseDir, forward, lateral)` — `(up + right * lateral/R).normalized` — сдвиг по дуге на `lateral` метров.
- `RouteOffsetDir(s, lateral)` — то же для точки на маршруте.
- `MakeSurfaceFrame(name, dir, forward, parent, lift)` — создать фрейм на поверхности: позиция `Center + dir * (SurfaceHeight(dir)+lift)`, поворот `LookRotation(fwd, up)`. Все объекты на планете ставятся в такие фреймы, поэтому они «лежат» на сфере.

### 6.5. Дорога и площадки
- `BuildRoadAndPads()`:
  - Строит массив вершин ленты: на каждом шаге 4 м — левая и правая кромки на ±2,45 м от центра, высота `RouteRadii + 0.07`.
  - `tris` содержит по 2 треугольника в каждую сторону (лента двусторонняя).
  - Создаёт `MeshObject` слоя `Terrain` без коллайдера (коллайдер — у рельефа под дорогой).
  - Стартовая площадка: цилиндр радиусом 7 м + `BuildPadRing` (пунктирное кольцо из сегментов).
  - Финальная: цилиндр радиусом 13 м + два кольца + стрелка из трёх кубов.
- `BuildPadRing(parent, radius, segments, y)` — ставит `segments` кубиков по окружности, каждый повёрнут по касательной.

### 6.6. Стартовая площадка
`BuildStartSiteAndFootprints()` создаёт:
- «Орёл»: цилиндр-ступень, куб-кабина, окна, стыковочный узел, 4 наклонные опоры с пятками, сопло.
- Флаг: стойка, оранжевое полотнище, кремовая полоса.
- Табличку на наклонной стойке.
- Kenney: `rover` (1.6), `barrel`, `barrels`, `craft_cargoA`.
- 16 следов: интерполяция от лендера к двери фургона, на каждом шаге точка на поверхности, смещение влево/вправо (0,16 м), кубик 0,16×0,025×0,36, ориентирован по ходу.

### 6.7. Чекпоинты и терминал
- `BuildCheckpoints()`: доли маршрута `{0, 0.34, 0.67, 1}`; стартовый маяк слева (−6,5 м), остальные справа (+5 м), финальный +7,5 м.
- Каждый маяк: основание, мачта, панель, светящаяся вставка, верхний ромб (`BeaconTop` с уникальным материалом), антенна, флажок.
- В списки пишутся: дуга, позиция (`frame.position + up*1.2`), `Renderer` верхушки, флаг активности.
- Терминал: тумба, экран, Kenney `machine_generator`, оранжевый бак. `_terminalPos = term.position + term.up*0.8`.
- `ActivateCheckpoint(index, silent)`: ставит флаг, обновляет `_lastCheckpoint`, меняет материал верхушки на зелёный светящийся, показывает тост (кроме `silent`).

### 6.8. Взаимодействия
- `FootPrompt(pos)`:
  - `<4.2 м` до капсулы → «E — открыть почтовую капсулу»;
  - `<3.4 м` до терминала → «E — заправить…» или «Топливо уже загружено»;
  - ближайший предмет в `<2.9 м` → «E — подобрать: имя ×N».
- `FootInteract(pos, player)`:
  - капсула → `UI.ShowNote`;
  - терминал → `Van.FuelLoaded = true`, тост;
  - предмет → `Inventory.Add`, при нехватке места — тост, иначе пометить `Taken`, скрыть объект и маркер, тост.
- `FireScanner(pos)`: всем неподобранным предметам в радиусе 60 м и капсуле ставит `MarkerUntil = Time.time + 5`, включает маркеры; тост с количеством целей.
- `DrivingPrompt(player)`: подсказка водителю в зависимости от расстояния до площадки, наличия топлива и чекпоинта.
- `TryOpenMap(player)`: проверяет, что фургон на площадке (<20 м), модуль стоит, финальный чекпоинт активен; вызывает `ShowMap()`.
- `ShowMap(hintOverride)`: формирует текст карточки следующей планеты, чек-лист из 6 пунктов (модуль, топливо, площадка, остановка, дверь, водитель), подсказку и вызывает `UI.ShowMap`.
- `CanLaunchNow()`: все условия запуска одним выражением.

### 6.9. `Update()`
1. Если надо — медленно вращает `_skyRoot` вокруг центра и крутит `_Rotation` скайбокса.
2. Если идёт взлёт (`_launching`) — выходит.
3. `Planet.UpdateStreaming(Player.transform.position)`.
4. `UpdateCheckpoints()` — если игрок или фургон ближе 11,5 м к неактивному чекпоинту, активирует.
5. `UpdateMarkers()` — скрывает маркеры с истёкшим временем.
6. `UpdateObjective()` — собирает строку цели: путь к финишу / заправить / сесть за руль / готово.
7. Если открыта карта: Enter → если `CanLaunchNow()` — закрыть карту и `StartCoroutine(LaunchRoutine())`, иначе обновить подсказку; Esc — закрыть.

### 6.10. `LaunchRoutine()` — перелёт
1. `_launching = true`, закрывает модалки, `Player.enabled = false`, `Van.InputEnabled = false`, `Van.LaunchLocked = true`, `Rigidbody.isKinematic = true`, обнуляет скорости.
2. Запоминает стартовую позицию, нормаль, камеру кабины и её базовую локальную позицию.
3. Титр «ЗАПУСК ДВИГАТЕЛЕЙ», тост.
4. 1,4 с тряски камеры на месте.
5. 4,2 с подъёма: `h = k^2.2 * 240 м` вдоль нормали, лёгкий наклон вперёд, усиливающаяся тряска.
6. Титр «ПОЛЁТ · следующая планета», `FadeTo(1, 0.9)`, пауза 0,5 с.
7. Восстанавливает камеру, считает новый сид `nextSeed = CurrentSeed * 1103515245 + 12345`, вызывает `BuildExpedition(nextSeed, ExpeditionIndex + 1)` — под чёрным экраном строится новая планета, дорога, чекпоинты, фургон и игрок на старте.
8. Пауза 0,7 с, `Player.enabled = true`, `FadeTo(0, 1.4)`.
9. `_launching = false`, тост о посадке.

**Важно:** во время `BuildExpedition` игрок и фургон не пересоздаются, а переносятся; камера игрока включается в `Player.SpawnAt`.

---

## 7. `PlayerRig.cs` — игрок

### 7.1. Состояния
`enum PlayerMode { OnFoot, InVan, Driving }`, свойство `Mode`.
- `OnFoot` — обычное движение по сфере.
- `InVan` — игрок «в салоне»: его корень ставится в локальную точку фургона, камера на 0,9 м выше (потолок низкий), движение ограничено прямоугольником салона.
- `Driving` — включена камера кабины и ввод фургона; корень игрока следует за водительским местом.

### 7.2. `Create` / `SpawnAt`
- Создаёт корень, камеру (FOV 78, near 0.05, far 16000), `AudioListener`, лочит курсор.
- `SpawnAt`: режим OnFoot, позиция, запоминает точку старта, ставит `_lookForward` вдоль дороги, сбрасывает скорости/HP/шлем, выключает вид из кабины, включает камеру и слушатель, обновляет трансформ камеры.

### 7.3. `Update()` — порядок обработки
1. Если `_respawning` — выход.
2. Тик冷却 сканера.
3. Если открыта записка (`UI.NoteOpen`): E/Esc закрывают, здоровье тикает, остальной ввод заблокирован.
4. Если открыта карта (`UI.MapOpen`): здоровье тикает, ввод заблокирован (карту обрабатывает `WorldBootstrap.Update`).
5. Tab/I — переключить рюкзак (не за рулём; иначе тост). Если рюкзак открыт: Esc закрывает, здоровье тикает, ввод заблокирован.
6. `HandleQuickSlots()` — цифры 1–5.
7. По режиму: `UpdateOnFoot`, `UpdateInVan`, `UpdateDriving`.
8. `UpdateHealthAndStatus(dt)`.

### 7.4. `UpdateOnFoot(dt)`
- Мышь: `_lookForward` вращается вокруг `up` на `delta.x * 0.115`; `_pitch` меняется на `-delta.y * 0.115`, ограничен ±85°.
- WASD → `wish` в касательной плоскости; Shift — скорость 5,6 вместо 4,0; `_velocity = Damp(...)`.
- Земля: `SphereCast` вниз из точки на 0,08+радиус выше ног; если стоим и вертикальная скорость <0, ставим `-2` (прижим).
- Прыжок: Space на земле → `_verticalSpeed = 3.4`.
- Гравитация: `_verticalSpeed -= 2.45 * dt`.
- `MoveCapsule(ref pos, move, up)` — капсульный каст + скольжение.
- `UpdateCameraTransform()`.
- Взаимодействие: если рядом дверь фургона — `HandleOnFootVan()`, иначе `World.FootPrompt` / `World.FootInteract` по E.
- Сканер: ЛКМ при выбранном слоте `scanner`; если `_scanCooldown <= 0` — `World.FireScanner`, ставим 5 с.
- H: надеть шлем, если снят; иначе тост «снять можно только в салоне…».
- Backspace: аварийно переносит к фургону (упрощённая версия).

`MoveCapsule`: до 3 итераций `Physics.CapsuleCast`; при попадании проходит безопасную часть, остаток проецирует на плоскость удара (скольжение). Маска — Terrain, Van, Prop.

### 7.5. Фургон снаружи
- `TryGetVanDoor`: переводит позицию игрока в локальные координаты фургона; «у двери» = `x∈(0.65..3.2)`, `z∈(-0.75..1.85)`, `|y|<3.5`.
- `HandleOnFootVan`:
  - дверь закрыта → «E — открыть»; E → `Van.TrySetSideDoor(false)`;
  - дверь открыта → «E — войти · G — закрыть»; E → `EnterVan()`, G → `Van.TrySetSideDoor(true)`.

### 7.6. В салоне
- `EnterVan`: режим InVan, `_vanLocal = (0.52, 0.66, 0.55)`, камера игрока, тост с подсказкой.
- `UpdateInVan`: мышь вращает взгляд; WASD двигает в локальных X/Z фургона (2,2 м/с) с ограничением `x∈[-0.78..0.78]`, `z∈[-1.95..1.42]`; корень = `Van.TransformPoint(_vanLocal)`.
- Q — радио; H — `ToggleHelmetInVan()`.
- G у двери — переключить дверь; у двери: если закрыта — «E — открыть», если открыта — «E — выйти»; у водительского сиденья (`x<−0.02, z∈0.45..1.35`) — «E — сесть за руль».
- `ToggleHelmetInVan`: снять можно только если `Van.SideDoorClosed`; иначе тост. Надеть можно всегда.

### 7.7. За рулём
- `EnterDriving`: режим Driving, `Van.SetDrivingView(true)`, `Van.InputEnabled = true`, камера игрока выключается (**слушатель остаётся включён**), тост с управлением.
- `ExitDriving` (только при скорости <1,0): режим InVan, выключает вид из кабины, включает камеру игрока, ставит `_vanLocal` рядом с сиденьем.
- `UpdateDriving`: корень следует за водительским местом (для звука), Q — радио, H — шлем, M — `World.TryOpenMap(this)`, E — выход из-за руля на остановке; подсказка от `World.DrivingPrompt`.

### 7.8. Выход из фургона
`ExitVan`: только при открытой двери; режим OnFoot; точка справа от двери (`local (1.75, 0, 0.5)`) проецируется на поверхность планеты; камера включается.

### 7.9. Здоровье
`UpdateHealthAndStatus(dt)`:
- `inVan` — режим InVan или Driving;
- `sealedInside = inVan && Van.SideDoorClosed`;
- `exposed = !_helmetOn && !sealedInside`;
- если `exposed`: `hp -= 2*dt`; иначе если `sealedInside && hp<100`: `hp += 2*dt`;
- `hp = Clamp(hp, 0, 100)`;
- `UI.SetStatus(hp, helmetOn, inVan, doorClosed)`;
- при `hp <= 0` запускает `RespawnRoutine`.

`RespawnRoutine`: `_respawning = true` → тост → `FadeTo(1, 0.9)` → пауза 0,8 с → `hp = 50`, `helmetOn = true` → если фургон есть: режим InVan, `_vanLocal=(0.35,0.66,0.35)`, камера игрока, корень в салоне; иначе на `_spawnPos` → `FadeTo(0, 1.0)` → `_respawning=false` → тост.

---

## 8. `VanRig.cs` — фургон

### 8.1. Создание
`Create(parent, world, worldPos, up, forward)`:
- создаёт корень, ставит в позицию и `LookRotation(forward, up)`;
- `AddComponent<VanRig>()`, `World = world`;
- `BuildVisuals()`, `BuildPhysics()`, `BuildMirrors()`, `BuildRadio()`.

### 8.2. `BuildVisuals()`
Строит из примитивов:
- пол, крышу, нижние борта, оранжевые полосы, верхние балки;
- стойки окон (средняя стойка только слева, чтобы справа был проём двери);
- заднюю стенку с «окном» и фонарями;
- капот, панель, бамперы, решётку, фары, «дворник»;
- приборную панель, радио, сиденья (водитель, пассажир, задний диван), верстак, ящик;
- рулевое колесо (`SteeringWheel`) с ободом, спицами, ступицей, перчатками и рукавами;
- боковую дверь (`SideDoor`) из половин, стекла, полосы, ручки — отдельный объект, который потом ездит по Z;
- корпуса зеркал и кронштейны;
- орбитальный модуль: оранжевый бак, два сопла, направляющие багажника;
- камеру водителя `CockpitCamera` в точке `(-0.45, 1.50, 0.88)`, наклон 5° вниз, FOV 78, near 0.05, far 16000, `depth=2`, выключена;
- 4 колеса: пивот + шина-цилиндр + ступица + оранжевая накладка; колёса — дочерние корню фургона.
В конце все объекты получают слой `Layers.Van`.

### 8.3. `BuildPhysics()`
`Rigidbody`: масса 1600, `useGravity=false`, linearDamping 0.05, angularDamping 1.2, Interpolate, ContinuousDynamic.
`BoxCollider`: центр `(0, 1.16, 0)`, размер `(1.95, 1.44, 4.75)` — низ коллайдера на ~0.44 м над землёй, чтобы кузов не тёрся о грунт.

### 8.4. `BuildMirrors()`
Три камеры (задняя, левая, правая) смотрят назад, каждая рендерит в `RenderTexture 256×144`; на месте зеркал — кубики-экраны с URP/Unlit-материалом и этой текстурой. Камеры включаются только в `SetDrivingView(true)`.

### 8.5. Радио
`BuildRadio`: `AudioSource` (spatialBlend 0.25, loop, playOnAwake=false), клипы из `RadioSynth`.
`CycleRadio`: 0 → выкл; 1 → «Тишина FM» (громкость 0.32); 2 → «Волна 666» (0.42); тост.

### 8.6. Дверь и вид
- `TrySetSideDoor(closed)`: если открываем на скорости >2 — тост и `false`; иначе меняет `SideDoorClosed`.
- `SetDrivingView(active)`: включает/выключает `_cockpitCamera` и все камеры зеркал.
- `Teleport(pos, up, forward)`: `isKinematic=true`, ставит позицию/поворот, обнуляет скорости, `isKinematic=false`, `LaunchLocked=false`, `InputEnabled=false`.
- `SelfRight()`: выравнивает кузов по нормали, приподнимает на 1,2 м, обнуляет скорости, тост.

### 8.7. `Update()`
- Если `InputEnabled && !LaunchLocked`: W/S → `targetThrottle`, A/D → `targetSteer`, Space → ручник, R (удержание 1,2 с) → `SelfRight()`.
- `_throttle`, `_steer` сглаживаются `Damp`.
- Дверь: если открыта и скорость >2 — закрывается; `_doorOpen` плавно едет к 0/1; `SideDoor.localPosition.z = 0.52 − 1.12*_doorOpen`.
- Руль: `localRotation = Euler(90, 0, -steer*130)`.
- Радио: громкость плавно снижается, если игрок дальше 14 м.

### 8.8. `FixedUpdate()` — физика
1. `up = Up(transform.position, center)`.
2. Силы: гравитация `-up * 2.45 * масса`, прижим `-up * 2300`.
3. Стабилизация наклона: `tiltAxis = cross(transform.up, up)`; `tiltAngular` — угловая скорость без рыскания; `AddTorque(tiltAxis*62000 − tiltAngular*9500)`.
4. `fwd`, `right`, `forwardSpeed`, сглаживание угла руля.
5. Для каждого из 4 колёс:
   - луч из точки крепления вниз на `0.86` м по слою Terrain;
   - если попал: `compression = 0.86 − hit.distance`; `springVel = dot(velocity(mount), -up)`;
   - сила пружины `max(0, compression*7800 − springVel*950)` вверх в точке крепления;
   - передние колёса повёрнуты на `_steerSmooth` градусов; `wheelForward = AngleAxis(angle, up) * fwd`;
   - тяга: вперёд при `throttle>0` и `forwardSpeed<18`: `throttle*7200*0.25`; назад при `throttle<0` и `forwardSpeed>-6`: `throttle*7200*0.18`; без газа — накат 900 Н, ручник — 5200 Н;
   - боковое трение: `-latSpeed*3600`, ограничено ±14000 Н;
   - накопление угла вращения колеса `_spin += fwdSpeed / 0.42 * dt`.
6. Если есть сцепление — добавочный момент рыскания `steer * speedFactor * 5200`.

### 8.9. `LateUpdate()` — визуал колёс
Для каждого колеса: если луч попал, центр колеса = `hit.point + up*0.42`; иначе колесо висит на отбое. Ориентация: `LookRotation(wheelForward, up) * Euler(spin, 0, 0)`.

**Почему физика именно такая:** лучевая подвеска дешевле и стабильнее `WheelCollider` на сфере; прижимная сила и стабилизация не дают фургону улетать с кратеров; момент рыскания помогает поворачивать на льду/в низкой гравитации.

---

## 9. `RadioSynth.cs` — звук

- `LoopFreq(hz, seconds)` — округляет частоту до целого числа периодов за длину клипа, чтобы петля была бесшовной.
- `BuildTishinaFm()`: 12 с, 6 нот (110, 164.81, 220, 277.18, 329.63, 440 Гц), синусы + вторая гармоника, медленное «дыхание» громкости; `AudioClip.Create` + `SetData`.
- `BuildWave666()`: 14 с; низкий гул 42 и 63 Гц; два «китовых» голоса с фазовой модуляцией (вой) и медленной огибающей; редкие случайные щелчки; тихий шум «давления». Всё сводится с запасом по амплитуде.

---

## 10. `GameUI.cs` — интерфейс

- `Build()`: создаёт Canvas (ScreenSpaceOverlay, scale 1920×1080), системный шрифт, вызывает `BuildHud`, `BuildInventory`, `BuildNote`, `BuildMap`, `BuildOverlays`.
- `BuildHud`: панель цели, прицел-точка, подсказка управления, панель контекстной подсказки, статус HP/шлема, 5 быстрых слотов, панель тоста.
- `BuildInventory`: затемнение на весь экран, центральная панель, 20 ячеек (5×4), 5 быстрых слотов, подсказка.
- `BuildNote`: «бумажная» панель с заголовком, автором, телом и подсказкой.
- `BuildMap`: панель с заголовком, описанием планеты, чек-листом, подсказкой.
- `BuildOverlays`: `CanvasGroup` для крупного титра и `Fade`-картинка на весь экран.
- `Bind(Inventory)`, `RefreshHotbar()` — обновляют быстрые слоты и подсветку.
- `SetObjective`, `ShowPrompt`, `Toast`/`HideToast`, `SetStatus`.
- `SetInventoryOpen(bool)`: ставит флаг `InventoryOpen`, включает/выключает корень, при открытии вызывает `RefreshInventoryUI`.
- `RefreshInventoryUI`: заполняет 20 ячеек (имя, количество/«1 шт.», цвет) и 5 быстрых слотов.
- `ShowNote/CloseNote`, `ShowMap/CloseMap` (флаги `NoteOpen`, `MapOpen`), `CloseAllModals`.
- `ShowTitle`: текст титра + таймер; `Update` плавно гасит `CanvasGroup.alpha`.
- `SetFade(alpha)` и `FadeTo(target, duration)` — корутина плавного затемнения (на `unscaledDeltaTime`).
- `Update`: скрывает тост по таймеру, гасит титр.

**Как читать UI-код:** `RuntimeKit.UiPanel("Objective", root, PanelBg, anchorMin(0,1), anchorMax(0,1), pivot(0,1), anchoredPos(28,-24), size(660,92))` — панель в левом верхнем углу; `UiText("Title", obj, "ЭКСПЕДИЦИЯ", font, 24, Accent, UpperLeft, ...)` — текст внутри неё.

---

## 11. `PrototypeSetup.cs` — редакторная обвязка

- `CreateSceneMenu` — пункт меню «Lunar Van → Создать сцену прототипа»: слои → сцена → самотест.
- `SetupAndTest` — точка входа для batchmode: логирует старт, вызывает всё выше, пишет `SETUP_AND_SELFTEST_OK` / `SETUP_AND_SELFTEST_FAILED`, при провале `EditorApplication.Exit(2)`.
- `SetupLayers` — через `SerializedObject(TagManager.asset)` задаёт имена слоёв 6, 8, 9, 10, 11.
- `CreateScene` — новая пустая сцена, объект `WorldBootstrap` с `startSeed=1969`, `planetRadius=2400`, `routeLength=650`; сохраняет `Assets/Scenes/LunarVan_Prototype.unity`, добавляет её первой в Build Settings, задаёт `companyName`, `productName`, `colorSpace=Linear`.
- `RunSelfTest` — без запуска игры создаёт временную `PlanetTerrain(1969, 2400)`, проверяет длину маршрута, радиусы старта/финиша, генерацию чанков у старта (≥5 мешей, ≥1 коллайдер) и ровность дороги на 100-м (`|SurfaceHeight − RouteRadius| < 0.05`), затем удаляет временный объект.
- `CaptureGameplayGui` / `CaptureHook` — эксперимент с автоскриншотом через GUI-редактор; для реальной проверки используется рендер в `RenderTexture` из PlayMode-теста.

---

## 12. `WorldSmokeTests.cs` — сквозной тест

Один `[UnityTest]`:
1. Подписывается на `Application.logMessageReceived` и собирает `Error`/`Exception`.
2. Грузит `LunarVan_Prototype`, ждёт 2,5 с.
3. Проверяет, что `WorldBootstrap`, `Planet`, `Player`, `Van`, `UI` не null, маршрут >600 м, есть коллайдеры рельефа.
4. Через `Player.PlayerCamera` рендерит кадр в `RenderTexture 1600×900` и сохраняет `Logs/gameplay_view.png`.
5. Через рефлексию читает приватные `_padCenter`/`_padUp`, строит чанки у финиша, переносит туда игрока и фургон, заправляет, вызывает приватный `EnterDriving`.
6. `TryOpenMap` → проверяет `UI.MapOpen`; `CanLaunchNow` → true; закрывает карту, запускает `LaunchRoutine`; ждёт 10,5 с.
7. Проверяет `ExpeditionIndex == 2`, `Player.Mode == OnFoot`, `Van.FuelLoaded == false`, маршрут новой планеты есть; ошибок в логе нет.

Рефлексия используется только в тесте, чтобы не открывать приватные методы производства наружу.

---

## 13. Куда что добавлять дальше

| Задача | Файлы |
|---|---|
| Новый предмет/ресурс | `Inventory.cs` (старт), `WorldBootstrap.BuildPickups` (визуал), `LORE`/рецепты позже |
| Новый рецепт/крафт | новый `CraftingSystem.cs`, вкладка в `GameUI.BuildInventory` |
| XP/навыки | новый `Progression.cs`, вызов из `PlayerRig`/`WorldBootstrap`, вкладка «Навыки» в `GameUI` |
| Препятствие «Первый кратер» | `PlanetTerrain.BuildRoute` (деформация рельефа), `WorldBootstrap.BuildExpedition` (ящик с досками) |
| Сеть Fish-Net | `NetworkManager` в сцене, `NetworkObject` на фургоне/игроке/POI; `WorldBootstrap` разделить на серверную/клиентскую части |
| Сохранение | `SaveSystem.cs`; данные уже перечислены в ТЗ, раздел 10 |
| Динамические следы | новый `TrackDecals.cs` на клиенте, пул 256 декалей |

---

## 14. v0.4 — что изменилось в коде (баги, меню, настройки, сохранение)

### 14.1. Исправление проваливания персонажа (`PlayerRig.cs`)
- `UpdateOnFoot` переписан: горизонтальный шаг идёт через `MoveCapsule(..., ObstacleMask)` — сталкиваемся только с фургоном и декором. Рельеф больше не участвует в горизонтальном капсульном касте.
- Новый `TrySnapToGround(pos, up, maxDist, out snapped, out normal)`: пускает луч из точки **над ногами** вниз по слою `Terrain`; если земля в пределах `maxDist`, возвращает точку на меше и нормаль. Ноги ставятся на `hit.point + hit.normal * 0.03`.
- На земле: после горизонтального шага вызывается `TrySnapToGround(..., 1.1 м)`. Если склон ≤52° — ставим ноги на меш. Если круче — откатываемся на старую позицию. Если земли нет — переходим в полёт.
- В воздухе: `_verticalSpeed -= Gravity*dt`, вертикальный шаг через `MoveCapsule(..., MoveMask)`, затем при падении `TrySnapToGround(..., 0.4 м)` — мягкая посадка. Даже если капсульный каст что-то пропустил, луч сверху вернёт игрока на поверхность.
- `SpawnAt` и `RestoreFromSave` дополнительно прижимают игрока к мешу рельефа.
- `_grounded = true` стартует со спавна; прыжок снимает флаг и слегка приподнимает (`+0.05 up`), чтобы луч не «прилип» в тот же кадр.

### 14.2. Исправление прыгающего фургона (`VanRig.cs`)
- В `FixedUpdate` строка силы пружины: было `compression * SpringStiffness - springVel * SpringDamper`, стало `+ springVel * SpringDamper`. `springVel = dot(velocity(mount), -up)`: при сжатии он положительный, и демпфер теперь **сопротивляется** сжатию, а не раскачивает кузов.
- Константы большого фургона: `SpringStiffness = 9000`, `SpringDamper = 2400`, `Downforce = 3000`, масса 2200, колесо R=0,52, `SuspensionRest = 1.0`, точки крепления `(±0.98; 0.80; 2.25/-2.15)`.
- `Teleport` теперь синхронизирует и `Rigidbody.position/rotation`, вызывает `Physics.SyncTransforms()` и повторно фиксирует позу после `isKinematic=false` — тело больше не «возвращается» в старую точку.

### 14.3. Дверь и выход из-за руля
- `VanRig.TrySetSideDoor(bool)` больше не проверяет скорость; в `Update` удалено авто-закрытие. Дверь всегда управляется игроком.
- `PlayerRig.UpdateDriving`: `E` (`GameAction.Interact`) вызывает `ExitDriving()` всегда, без проверки скорости. `ExitDriving` ставит игрока в салон рядом с сиденьем.
- `VanRig.InUpdate` (дверь): `lp.z = 0.85f - 1.55f * _doorOpen` — большой проём.

### 14.4. Большой фургон (`VanRig.BuildVisuals`)
- Новые габариты: пол 6,2 м, крыша 6,35 м, ширина 2,45 м, высота салона ~2 м. Пол на y=0.72, потолок ~2.775.
- 4 сиденья: `DriverSeat (-0.65, 1.0, 1.5)`, `PassengerSeat (0.65, 1.0, 1.5)`, `RearSeatLeft (-0.55, 1.0, -0.75)`, `RearSeatRight (0.55, 1.0, -0.75)`.
- Верстак и ящик — в грузовом отсеке (z ≈ −2.45). Боковая дверь — проём z ≈ 0.05…1.65.
- Камера водителя: локальная `(-0.65, 2.03, 1.42)`, Euler(5,0,0). Руль `(-0.65, 1.78, 2.05)`, перчатки и рукава — его дети.
- Зеркала: экраны `(0,2.40,2.60)`, `(±1.425,1.86,2.40)`; камеры `(0,2.5,-3.4)`, `(±1.65,1.9,-3.6)`.
- `BoxCollider`: центр `(0,1.55,0)`, размер `(2.45,2.25,6.6)`.

### 14.5. `PlayerRig`: новые локальные координаты салона
- `VanFloor = 0.76`, `VanHalfWidth = 1.02`, `VanEyeHeight = 1.55`.
- Вход: `(0.82, 0.76, 0.95)`. Границы ходьбы: x ∈ [−1.02;1.02], z ∈ [−2.05;1.92].
- Зона двери: x>0.45, z ∈ (0;1.8). Зона водительского сиденья: x<−0.18, z ∈ (1.0;2.05).
- Выход наружу: локальная точка `(2.25, 0, 0.9)` → проекция на поверхность. Зона снаружи у двери: x ∈ (0.8;4.1), z ∈ (−0.35;2.05).
- `ReadMove`, шлем, дверь, взаимодействие, радио, карта, прыжок/бег, ручник теперь читают `GameSettings.Pressed/Held(GameAction...)`, а не жёстко заданные клавиши. Чувствительность и инверсия мыши берутся из `GameSettings`.
- `CapturePlayerSave(id, isHost)` — снимок игрока; `RestoreFromSave(ps, van)` — восстановление режима (пешком/в салоне/за рулём), инвентаря, HP, шлема, камеры.

### 14.6. `GameSettings.cs`
- Статические поля: громкости, чувствительность, инверсия, индексы разрешения/качества/FPS.
- `Load()/Save()` — PlayerPrefs (`lv_*`).
- `Pressed/Held(GameAction)` — `Keyboard.current[KeyFor(a)]`.
- `SetKey(action, key)` — переназначение и сохранение.
- `ApplyQuality()` — `QualitySettings` + рефлексия свойств URP-ассета (`renderScale`, `shadowDistance`).
- `ApplyFps()` — `vSyncCount=0`, `Application.targetFrameRate` из `FpsOptions`.
- `ApplyResolution()` — `Screen.SetResolution(..., Windowed)`.
- `ApplyAll()` — звук + качество + FPS + разрешение (если выбрано).

### 14.7. `SaveSystem.cs`
- `ItemSave`, `PlayerSave` (включая `List<ItemSave> slots/quick`), `VanSave`, `SaveData` (включая `List<PlayerSave> players`).
- `SaveSystem.Save(data)` — JSON в `persistentDataPath/saves/slot1.json`, временный `.tmp`, `File.Replace` с `.bak` или `File.Move`.
- `TryLoad(out data)`, `HasSave()`, `SlotPath()`.
- `PackInventory/PackQuick/UnpackInventory` — преобразование `Inventory` ↔ сохранение.
- `GameSession` — `LoadOnStart`, `StartNewGame()`, `ContinueGame()`, `GoToMainMenu()`.

### 14.8. `WorldBootstrap`: сохранение и загрузка
- `Start()`: `GameSettings.Load/ApplyAll`, `UiWidgets.EnsureEventSystem`, `PauseMenu.Create(this)`, затем если `GameSession.LoadOnStart` — `SaveSystem.TryLoad` + `ApplySaveData`.
- `CreateSaveData()`: сид, номер экспедиции, `players` (сейчас один хост; в мультиплеере сюда добавляются все клиенты), фургон, чекпоинты, индексы подобранных предметов.
- `ApplySaveData(data)`: `BuildExpedition(seed, index)` → восстановление фургона (`Teleport`, топливо, дверь, модуль) → `Planet.Refresh(focus)` → `Player.RestoreFromSave` → восстановление чекпоинтов (материалы/флаги/`_lastCheckpoint`) → скрытие подобранных предметов → `UpdateObjective`.
- `Update()` и `PlayerRig.Update()` не работают, пока открыта пауза.

### 14.9. UI и меню
- `UiWidgets.EnsureEventSystem()` — создаёт `EventSystem + InputSystemUIInputModule`, `sendNavigationEvents=false` (Tab/пробел не нажимают кнопки в игре).
- `UiWidgets.MakeButton` — `UiPanel + Image + Button + Text`, координаты от левого верхнего угла родителя.
- `UiWidgets.MakeSlider` — фон, Fill Area, Handle Slide Area, `Slider` с `fillRect`/`handleRect`.
- `SettingsPanel` — `Build`, `Open/Close`, `Rebuild`, `BuildAudio/BuildGraphics/BuildControls`, `Update` (захват клавиши при переназначении; Esc отменяет и выставляет `ConsumedEscapeThisFrame`).
- `MainMenuController` — `Awake`: настройки, 3D-фон, UI, EventSystem. `BuildBackdrop`: камера, скайбокс, Земля (NASA texture), сфера-горизонт Луны (повёрнута, чтобы полюс не давал пик), Kenney-камни/кристаллы/фургон, свет. `BuildUi`: левая панель, заголовок, кнопки, панель комнаты, `SettingsPanel`. `Update`: Esc закрывает настройки/комнату.
- `PauseMenu` — `Create(world)`, `Build` (Canvas sortingOrder 300, кнопки, `SettingsPanel`), `Open/Close` (timeScale, курсор, ввод фургона), `SaveNow` (`world.CreateSaveData` + `SaveSystem.Save`), `GoMainMenu`, `Update` (Esc: настройки → пауза → открытие паузы).
- `GameUI.Build` — Canvas теперь с `GraphicRaycaster`; шрифт из `RuntimeKit.UiFont()`.
- `MainMenu.unity` создаётся в `PrototypeSetup.CreateMenuScene()`; Build Settings: `[MainMenu, LunarVan_Prototype]`.

### 14.10. Тест
`WorldSmokeTests.cs` теперь проверяет: загрузку игры, стоящего игрока (delta −0.23 м), стоящий фургон (0.01 м/с), симулированные ходьбу/прыжок (Input System: `AddDevice<Keyboard>`, `QueueStateEvent`), скриншот, перелёт, паузу, все вкладки настроек, сохранение/загрузку, загрузку `MainMenu` и скриншот фона.

---

## 15. v0.4.1 — исправления по багам игрока

- **Камера за рулём (`PlayerRig.UpdateDriving`)**: добавлен обзор мышью. `Mouse.current.delta` читается только при `Mouse.current != null`; `_driveYaw` ограничен ±80°, `_drivePitch` — от −28° до +35°; `CockpitCamera.localRotation = Euler(7° − pitch, yaw, 0)`. Никаких обращений к уничтоженным объектам/камере нет — вылет исключён.
- **Большой жилой RV (`VanRig.cs` переписан)**: ~8,2×2,7×3,4 м, пол 0,95 м, потолок ~3,25 м; кремовый кузов с оранжевой и тёмной полосами; 4 сиденья, столик, кухня/верстак, шкаф, задняя лестница, багажник и маркиза на крыше. Масса 3000 кг, колёса R=0,58, подвеска `SuspensionRest=1.22`, `K=11000`, `D=3600`, `Downforce=4500`.
- **Ступени и вход без клавиш**:
  - `VanRig.BuildStairs()` создаёт отдельный объект `VanStairs` (не ребёнок Rigidbody!) со ступенями на слое `Layers.Step = 12` и коллайдерами; `SyncStairs()` в `LateUpdate`/`Teleport` копирует позу фургона.
  - `PlayerRig.TrySnapToGround` теперь ищет землю по маске `Terrain | Step` — игрок физически поднимается по ступеням.
  - `PlayerRig.UpdateOnFoot`: при заходе на площадку (`local x 0.95..1.90, z 0.20..1.80, y > 0.82`) вызывается `EnterVan()`; рядом со ступенями показывается подсказка без клавиши.
  - `PlayerRig.UpdateInVan`: в дверном проёме `x` можно вести до 1,34; при `x > 1,22` вызывается `ExitVan()` — игрок оказывается на площадке и сам спускается по ступеням.
  - `VanRig.UpdateAutoDoor`: дверь сама открывается, когда игрок снаружи у ступеней (`OnFoot`, `local x 1.25..4.2`, `z 0.08..1.95`) или внутри идёт к выходу (`InVan`, `x > 0.15`), и закрывается через 0,55 с после ухода. `GameAction.Door` убран из списка переназначаемых действий.
- **Руль (`VanRig.BuildVisuals` / `Update`)**: пивот `SteeringWheel` имеет нейтральный поворот, визуал руля — в дочернем `WheelRig` с поворотом X=90°. В `Update`: `localRotation = Euler(0, 0, -_steer * 140°)` — вправо (D, `_steer > 0`) руль идёт по часовой стрелке.
- **Положение водителя**: `CockpitCamera` поднята в `(-0.68, 2.72, 2.02)`, базовый наклон 7° вниз; приборная панель низкая (верх ~2,2), дорога видна.
- **Иконки**: `RuntimeKit.IconSprite(id)` грузит PNG из `Resources/Prototype/Icons/` и кэширует `Sprite`; `GameUI` создаёт `Image`-иконки в 20 ячейках рюкзака (`_slotIcons`), в HUD-слотах (`_quickIcons`) и в окне рюкзака (`_quickSlotIcons`), включает их в `RefreshHotbar`/`RefreshInventoryUI`. Иконки: metal_scrap, ice, planks, electronics, crystal, polymer, scanner, multitool, unknown.
- **Тест**: добавлена проверка иконок (`icons ok: Icon_metal_scrap, Icon_ice`); все прежние проверки (устойчивость, ходьба/прыжок, перелёт, пауза, настройки, сохранение/загрузка, меню) проходят.


---

## 16. v0.5.0 — механика фургона в духе RV There Yet (исправления 9 багов)

- **Реальный дверной проём (`VanRig.BuildVisuals`, `BuildPhysics`)**: правый борт ниже окон разделён на `RightLowerFront`/`RightLowerRear`, полосы — на `StripeOrangeRFront/RRear` и `StripeRustRFront/RRear`; между ними проём z 0,17…1,83. Вместо одного `BoxCollider` — пять: `left` (x −1,36…0,58), `front` (z 1,88…4,325), `rear` (z −4,125…0,12), `sill` (y 0,69…0,92) и `header` (y 2,85…3,19). Капсула игрока (радиус 0,35, высота 1,8) свободно проходит в проём, ничего не перекрывает путь.
- **Выдвижная лестница (`BuildStairs`, `AddStep`, `SyncStairs`)**: `VanStairs` — отдельный объект в `Actors` (не ребёнок Rigidbody). `Landing` (верх 0,95) и `Step1..3` (0,68 / 0,41 / 0,14) — тонкие пластины 0,045–0,05 м с полосами и оранжевой кромкой, две наклонные направляющие. `SyncStairs` сдвигает корень на `-1,48 * (1 - _stepsExtend)` по X и включает коллайдеры (`_stepColliders`, слой `Step`) только при `_stepsExtend > 0,82`. В убранном виде лестница целиком под кузовом.
- **Дверь и ступени (`UpdateAutoDoor`, `ToggleDoorFromInside`, `DoorOpenForEntry`)**: снаружи (`OnFoot`, локальные x 1,05…5,4, z 0,05…1,95) дверь открывается автоматически; из салона — только через `_manualDoorOpen` по кнопке E (`ToggleDoorFromInside`). `_doorOpen` и `_stepsExtend` анимируются вместе; при уходе игрока дверь закрывается через 0,65 с и ступени уезжают. `SetDrivingView(true)` (посадка за руль) закрывает дверь и убирает ступени.
- **Стоянка и езда (`SetParked`, `Update`, `FixedUpdate`)**: без `InputEnabled` фургон кинематический (`isKinematic = true`), скорости обнуляются; `FixedUpdate` выходит при `_parked`. `EnterDriving` вызывает `SetParked(false)`, `ExitDriving`/`EnterVan`/`ExitVan`/`SpawnAt` — `SetParked(true)`. Тяга `DriveForce = 28000` делится на 4 колеса (`* 0.25f`), задний ход `* 0.65 * 0.25`, тормоз 5200/колесо, ручник 40000/колесо, `LateralGrip = 9000`, момент рыскания 42000. `centerOfMass = (0, 1, 0)`.
- **Руль (`BuildVisuals`, `BuildTorusMesh`, `Update`)**: `BuildTorusMesh(0.23, 0.028, 36, 10)` — гладкий обод; `SteeringTilt` наклонён `Euler(-20, 0, 0)`, внутри `SteeringWheel` (пивот) с тремя спицами, ступицей, перчатками и рукавами. В `Update`: `localRotation = Euler(0, 0, -_steer * 140)`.
- **Зеркала**: в визуал добавлена балка `WindshieldHeader` (0; 3,14; 3,53); салонное зеркало `InteriorMirrorHousing` (0; 2,99; 3,40) на ножке `InteriorMirrorBracket` (0; 3,07; 3,42); боковые `MirrorLeft/RightHousing` (±1,72; 2,52; 3,45) на кронштейнах `MirrorArmL/R` (±1,53; 2,52; 3,45). Экраны `BuildMirrors`: салонный (0; 2,99; 3,388), боковые (±1,72; 2,52; 3,412), размеры 0,42×0,10 и 0,26×0,16.
- **Положение водителя**: `CockpitCamera.localPosition = (-0,68; 2,72; 2,12)`, руль в `(-0,68; 2,30; 2,52)`; `PlayerRig.UpdateDriving`/`RestoreFromSave`/`EnterDriving` держат корень в `(-0,68; VanFloor; 2,12)`.
- **Бесшовный вход/выход (`PlayerRig.UpdateOnFoot`, `EnterVan`, `UpdateInVan`, `ExitVan`)**: вход при `DoorOpenForEntry` и локальных x 0,45…1,34, z 0,34…1,66, y 0,68…1,55; `_vanLocal = (clamp(x − 0,22, 0,65…1,12), VanFloor, clamp(z, 0,42…1,58))`; `_lookForward = Tangent(_camera.transform.forward, van.up)`, `_pitch` сохраняется; `VanEyeHeight = 1,62`. Выход: в салоне `canExit = inDoorZ && DoorOpenForEntry`; при `x > 1,24` вызывается `ExitVan`: игрок ставится на площадку (1,46; 0,98; 1,0) с сохранением взгляда, прилипает к `Step`-коллайдеру, дверь остаётся открытой, пока игрок в зоне снаружи, затем закрывается сама.
- **Управление в салоне от камеры**: `UpdateInVan` вращает `_lookForward` мышью, `fwd = Tangent(_lookForward, up)`, `right = Cross(up, fwd)`, `wish = fwd*mv.y + right*mv.x`, `localWish = Van.transform.InverseTransformDirection(wish)`, `_vanLocal += localWish.xz * speed * dt`. У двери изнутри: E открывает (`SideDoorClosed` → false), при открытой двери E закрывает; у водительского сиденья E — `EnterDriving`.
- **Неподвижность персонажа (`TrySnapToGround`, `SpawnAt`, `RestoreFromSave`, `UpdateOnFoot`)**: зазор над мешем `up * 0.03` (раньше `hit.normal * 0.03` давало горизонтальный сдвиг на склоне каждый кадр); при отсутствии ввода и на земле `_velocity = Vector3.zero`.
- **Тестовый ввод (`GameSettings.SimHeld`, `SimPressed`)**: автотесты в batchmode не могут полагаться на фокус Input System, поэтому действия виртуально удерживаются/нажимаются через эти наборы (в игре null). `WorldSmokeTests`: два теста — прежний сквозной (устойчивость, иконки, ходьба 4,7 м + прыжок, перелёт, пауза, настройки, сохранение/загрузка, меню) и новый `Van_Door_Steps_SeamlessEntry_CameraMovement_And_Drive` (стоянка, дрейф 0, авто-дверь снаружи, подъём на 0,98 м и бесшовный вход, движение от камеры, кнопка изнутри, выход и спуск, авто-закрытие, разгон/поворот, парковка после выхода).


---

## 17. v0.5.1 — оригинальный дизайн лунохода «Полярный» (без копирования визуала RV There Yet)

Механика не менялась: все проверки v0.5.0 (2/2 PlayMode-теста) проходят без изменений. Переработан только `VanRig.BuildVisuals` и материалы/декор:

- **Корневой объект** переименован в `LunarHauler`; вспомогательные материалы — `HxHull`, `HxHullLight`, `HxArmor`, `HxAccent`, `HxHazard`, `HxDark`, `HxMetal`, `HxInterior`, `HxPanel`, `HxSeat`, `HxGlass`, `HxHeadlight`, `HxLed`, `HxTail`, `HxSolar`, `HxDeck`.
- **Оригинальный облик:** холодный серо-синий композит + графитовая броня + светящиеся ледяные синие линии + жёлтые акценты. Борта: `ArmorL/RFront/RRear`, `AccentL/RFront/RRear`, `TrimL/RFront/RRear`, `SealL/RFront/RRear`. Перед: `NoseLower/NoseUpper/NoseSlope`, `BumperFront`, `BullBarTop/Bottom`, `Grille` + ламели, круглые `HeadlightL/R` (`Cylinder`, Euler 90° по X) с синими кольцами `HeadlightRingL/R`, `LightBarHousing/Led`. Корма: `RearMain/RearLower/RearHatch`, металлический `RearHatchRing`, стекло `RearPorthole`, световое `RearPortholeRing`, вертикальные `TailL/R`, маркеры, буфер. Крыша: `SolarFrame/Panel/Led/Grid` с двух сторон, `RoofSpine` + `RoofSpineLed`, `SensorBase/Mast/Orb` + `SensorOrbRing`, `OrbitalBase` и две цилиндрические ёмкости `OrbitalTankL/R` с жёлтыми бандажами `OrbitalBand*` и соплами `NozzleL/R` + `NozzleGlowL/R`.
- **Салон:** бирюзовые кресла (`HxSeat`), тёмный композит (`HxInterior`), светлые панели (`HxPanel`), синяя подсветка `DashAmbient`, `RadioDisplay`, `UpperCabinetLed`, `CeilingLightL/R`, `CargoLid`; столешница камбуза — `HxCabinetTop()` (серо-синий композит). Рулевое колесо: тот же гладкий тор и пивот, но ступица жёлтая, рукава бирюзовые.
- **Колёса:** шина `HxDark`, диск `RimDisc` (металл), два синих кольца `RimRingOut/In` (тор `BuildTorusMesh(0.325, 0.03, 32, 8)`, поворот `(0,90,0)` — ось вдоль X), жёлтая ступица `HubCap`.
- **Ступени:** алюминий `HxStepAlu`, тёмные полосы, жёлтая кромка `HxStepNose`; геометрия `AddStep`/`SyncStairs` и коллайдеры не менялись.
- **Вспомогательные методы:** `HxTorus(name, parent, mesh, mat, localPos, localEuler)` — размещение тороидального объекта; `HxCabinetTop()` вместо `bodyOrangeTop()`. `MirrorHousing` использует `HxMirrorHousing`.
- **Габариты, проём, посадка, зеркала, камера, физика** остались прежними: `Floor/Roof/LeftLower/RightLowerFront/Rear`, стойки, `SideDoor` (новые цвета: `DoorArmor`, `DoorAccent`, `DoorTrim`, `DoorGlassSill`, `DoorTopAccent`, жёлтые `DoorHandle`/`DoorHazard`), `WindshieldHeader`, зеркала и их экраны — на тех же координатах.
- **Тесты:** `PrototypeScene_Boots_LaunchFlow_And_NextPlanet` и `Van_Door_Steps_SeamlessEntry_CameraMovement_And_Drive` — 2/2 пройдены; сборка Windows x64 успешна.


---

## 18. v0.5.2 — исправления рюкзака, тела, руля, прыжка, зеркал и ступеней

- **Курсор и клики в рюкзаке (`GameUI.SetInventoryOpen`, `MakeSlotButton`, `OnMainSlotClicked`, `OnQuickSlotClicked`)**: при открытии рюкзака `Cursor.lockState = None; Cursor.visible = true`, при закрытии — `Locked/false` (если не открыта пауза). Каждая из 20 ячеек и 5 быстрых слотов получает `Button` с `targetGraphic = Image` и колбэком. ЛКМ по занятой ячейке выбирает `_selectedSlot`; клик по быстрому слоту при выбранном предмете вызывает `Inventory.EquipToQuick(main, quick)` (обмен/перенос) и делает слот активным; без выбора клик по слоту делает его активным, повторный клик по активному — `Inventory.UnequipQuick(quick)`. Подсветка: выбранная ячейка и активный быстрый слот — `new Color(0.24, 0.44, 0.60, 1)`; строка `_invInfo` показывает «Выбрано: …», `_invFooter` — подсказки. Панель расширена до 1580×820, сетка и быстрые слоты остались на месте.
- **Предпросмотр персонажа (`GameUI.BuildCharacterPreview`, `PlayerBody`)**: справа в рюкзаке рамка `CharacterFrame` 310×600 с `RawImage`, `RenderTexture` 420×700 (`antiAliasing=2`) и камерой `PreviewCamera` (ортогонально не нужно: FOV 32, позиция (0; 1,32; 4,3), смотрит на (0; 1,0; 0)). Сцена `CharacterPreviewStage` размещена в (0; −4000; 0); модель `PreviewBody`, подиум и свет находятся на слое `Layers.Preview = 30`. Камера предпросмотра имеет `cullingMask = 1 << 30`, включена только при `InventoryOpen`; игровые камеры (`PlayerCamera`, `CockpitCamera`, зеркала) исключают слой 30. В `GameUI.Update` модель покачивается: `localRotation = Euler(0, sin(unscaledTime*0.7)*28°, 0)`.
- **`PlayerBody`**: `Create(parent, name, preview, layer)` строит из примитивов типового космонавта: таз, пояс с жёлтой пряжкой, корпус, нагрудная панель с бирюзовой полосой, рюкзак с LED-полосой и двумя баллонами, голова (`HeadRoot`: воротник, шея, шлем-сфера, визор, жёлтая полоса, два фонаря), руки (`ArmL/R`: плечо, верхняя часть, локоть, предплечье, манжета, кисть), ноги (`LegL/R`: бедро, колено с накладкой, голень, ботинок с жёлтым носком). `SetFirstPerson(true)` скрывает `HeadRoot`; `Animate(speed, grounded, dt)` качает руки/ноги по фазе шага (`sin * 28°` ноги, `sin * 22°` руки) и поджимает ноги в воздухе. В предпросмотре (`preview=true`) голова активна, в мире — скрыта.
- **Тело игрока (`PlayerRig.Create`, `UpdateBody`)**: тело создаётся дочерним корню, слой 0, голова скрыта. В `Update` после режима вызывается `UpdateBody`: в `Driving` тело выключается; иначе `position = transform.position − bodyForward * 0.40`, `rotation = LookRotation(bodyForward, up)`, `Animate(speed, grounded, dt)` (скорость в салоне — `_vanMoveSpeed = wish.magnitude * speed`). Смещение назад на 0,40 м убирает грудь из фокуса камеры: при наклоне вниз видны руки по бокам, ноги и ботинки.
- **Прыжок**: `Gravity = 8.5f`, `JumpSpeed = 4.2f` (высота `v²/(2g) ≈ 1.04 м`, время в воздухе ≈ 1 с) вместо `2.45/3.4` (~2.36 м).
- **Руки на руле (`VanRig.BuildDriveArms`, `ResetDriveArms`, `StartReGrip`, `SetArmSegment`, `UpdateDriveArms`)**: `DriverArms` — контейнер под `visual`, активен только при `SetDrivingView(true)`. Для каждой руки (`DriveArm`: `Upper`, `Forearm`, `Elbow`, `Cuff`, `Hand`, `Offset`, `ReGripFrom/To/T/Dur`) каждый кадр в `LateUpdate` считается угол хвата: `baseAngle` 145° (левая) / 35° (правая) + `spinDeg = -_steer * 140` + `Offset`. Допустимые дуги: левая 70…205°, правая −25…110°; при выходе за предел `StartReGrip(a, Offset ∓ 115°)` запускает перехват за 0,22 с с подъёмом кисти к водителю (`sin(πt) * 0.085` по локальной −Z руля). Точка хвата `wheelTilt.TransformPoint((cos a, sin a) * 0.24, −lift)` переводится в локальные оси `DriverArms` через `InverseTransformPoint` (важно: не мировые координаты!). Двухзвенная IK: плечи `(-0.68 ± 0.28; 2.22; 2.02)`, длины звеньев 0.35/0.35, локоть отводится наружу-вниз (`bend = (∓0.75, −0.65, 0)` с проекцией на перпендикуляр к руке). Кисть ставится с мировым поворотом `_wheelTilt.rotation * Euler(0,0,angle)`.
- **Зеркала (`BuildMirrorQuadMesh`, `BuildMirrors`)**: вместо кубов — плоские меши с UV `(1,0),(0,0),(1,1),(0,1)`, то есть по X UV развёрнуты (`u → 1−u`), нормаль −Z к водителю, треугольники `0,2,1, 2,3,1`. Камеры зеркал исключают слой Preview. Салонный экран перенесён с z=3,388 на z=3,368 (перед передней гранью корпуса 3,375), иначе корпус его закрывал. Материалы/меши сохранены в `_mirrorScreenMats`/`_mirrorScreenMeshes` для теста.
- **Ступени (`SyncStairs`)**: `hidden = 1 − _stepsExtend`, `slide = 1.56f * hidden`, `drop = 0.09f * hidden`, `_stairsRoot` ставится в `TransformPoint(-slide, -drop, 0)`. В убранном виде порожек имеет верх 0,86 (ниже пола 0,95) и центр x ≈ −0,10 — не накладывается на пол; при выдвижении снова ровно на уровне пола. Коллайдеры включаются при `_stepsExtend > 0.82`.
- **Тесты (`WorldSmokeTests`)**: три PlayMode-теста — `Inventory_Cursor_Preview_Stairs_Body_Mirrors_And_SteeringArms` (новый: убранные ступени ниже пола, курсор в рюкзаке, клики/экипировка/обмен/снятие, предпросмотр персонажа, тело при взгляде вниз, прыжок ~1,0 м, руки на руле с перехватом 115°, развёрнутые UV зеркал), `PrototypeScene_Boots_LaunchFlow_And_NextPlanet`, `Van_Door_Steps_SeamlessEntry_CameraMovement_And_Drive` — 3/3 пройдены. Скриншоты: `Logs/player_preview.png`, `Logs/body_look_down.png`, `Logs/van_cockpit.png`, `Logs/van_cockpit_steer.png`.


---

## 19. v0.6.0 — плоская Луна, оригинальная карта и шрифт BoldPixels

### Шрифт
- `BoldPixels.ttf` (Yūki / @YukiPixels, CC BY-SA 4.0, кириллица) лежит в `Assets/Resources/Prototype/Fonts/`; лицензия продублирована в `docs/third-party/`.
- `RuntimeKit.UiFont()`: `Resources.Load<Font>("Prototype/Fonts/BoldPixels")`, при отсутствии — `LegacyRuntime.ttf`. Весь UI (`GameUI`, `SettingsPanel`, `PauseMenu`, `MainMenuController`, `UiWidgets`) уже берёт шрифт через `RuntimeKit.UiFont()`, поэтому замена прошла в одном месте. Шрифт не модифицировался.

### Плоская Луна (`PlanetTerrain.cs` переписан)
- Мир — плоскость XZ, высота Y; `LunarMath.Up()` теперь всегда `Vector3.up`. `PlanetTerrain.Center` оставлен для совместимости, `Radius` — справочный.
- **API:** `BaseHeight(x,z)`, `SurfaceHeight(x,z)`, `HeightAt(Vector3)`, `PointOnSurface(x,z,lift)`, `WorldPoint(WorldPointFromWorld)`, `RoutePoints[]` (X,0,Z), `RouteRadii[]` (Y), `RouteDirs[]` (всегда up), `RouteArc[]`, `RouteForwardAt(s)`, `RouteRightAt(s)`, `RoutePointAt(s, lateral, lift)` (точка на рельефе со смещением вправо от дороги), `RouteWorldAt(s, lift)` (осевая линия), `RouteIndex(s)`, `RouteRadiusAt(s)`, `NearestRoute(x,z,out best,out dist)`.
- **Маршрут:** `BuildRoutePath()` интегрирует курс `heading += yaw*Step/4`, `yaw = sin(s*0.0115+seed*0.013)*0.022 + sin(s*0.026+1.7)*0.010 + sin(s*0.051+0.4)*0.004`, ограничение `heading ∈ [-1.15,1.15]`; старт (0,0), 660 м, шаг 4 м. `ComputeRouteHeights()` усредняет `BaseHeight` по окну ±4 точки.
- **Кратеры:** 8 «героев» вручную (`s`, `lateral`, радиус 18–50 м) + 26 случайных (радиус 7–26 м) с проверками: не наезжать на старт/финиш (`d < 45+r` / `50+r`) и на дорогу (`dist < r*0.55+18`), не пересекаться с другими (`< (R1+R2)*0.75`). `BaseHeight`: Fbm-холмы `±16 м`, чаша `-Depth*bowl`, вал `+0.24*Depth*rim`, центральная горка `+0.35*Depth` для `R>30` при `t<0.3`.
- **Выравнивание:** `SurfaceHeight` приплюсовывает стартовую площадку (радиус 10, переход до 24), финальную (14→32) и дорогу (`RoadHalfWidth=4.5`, `RoadShoulder=8`) к `RouteRadii[best]`.
- **Чанки:** квадратные 64×64 м вокруг фокуса; `Lod0Radius=128` (32×32, шаг 2 м, `MeshCollider`), `Lod1Radius=288` (16×16), `ActiveRadius=576` (8×8). Ключ `ChunkKey(cx,cz) = ((cx+32768)&0xFFFF) | (((cz+32768)&0xFFFF)<<16)`; распаковка БЕЗ приведения к `short` (иначе отрицательные/большие координаты ломаются). `Refresh` строит LOD0 синхронно, остальные в очередь; `ProcessQueue(4)` в `UpdateStreaming`. Меш: общие вершины `(x-baseX, SurfaceHeight(x,z)-pivotY, z-baseZ)`, UV `(x/32,z/32)`, треугольники `a,c,b` и `b,c,d` (нормаль вверх), `RecalculateNormals()`.
- **Текстура реголита:** `ApplyRegolithTexture(mat, seed, tint)` — 256×256; бесшовный шум через `Tile(u,v)` (4 сдвинутые копии Fbm, билинейное смешивание), три слоя (4.2/9.5/27), градиент тёмные моря → светлые возвышенности, редкие крапинки; `wrapMode=Repeat`, UV уже в метрах/32.

### WorldBootstrap / PlayerRig / меню
- `BuildSky`: `sunDir=(0.60,0.50,0.35)`, `earthDir=(-0.38,0.30,0.65)` (Земля видна на старте слева-сверху), планеты — как были.
- `BuildExpedition`: `_terrainMat` — белый Lit + `ApplyRegolithTexture`; фургон: `Planet.RoutePointAt(14, 4.3)+up*0.12`, `vanDir=up`, `vanFwd=RoadForwardAt(16)`; игрок: `RoutePoints[RouteIndex(8)]` + высота `RouteRadii[spawnIdx]+0.08`, `spawnDir=up`.
- Хелперы: `RouteIndex/RoadForwardAt/RoadRightAt` делегируют в `PlanetTerrain`; `RouteOffsetDir(s,lat)` теперь возвращает **мировую точку на грунте** (`Planet.RoutePointAt(s,lat)`), а `MakeSurfaceFrame(name, groundPos, forward, parent, lift)` берёт X,Z из `groundPos`, Y = `Planet.SurfaceHeight(x,z)+lift`, ориентация `LookRotation(Tangent(forward, up), up)`, `up=Vector3.up`. Благодаря этому все POI/чекпоинты/камни/предметы автоматически легли на плоский рельеф.
- `BuildRoadAndPads`: лента по всем точкам `RouteWorldAt(k*4, 0.07)` с кромками ±2.45 м; прерывистая осевая разметка `RoadDash` каждые 10 м; площадки 16 м и 26 м; кольца `PadIce` (ледяной синий). `BuildStartSiteAndFootprints`: следы между `site.position` и `RouteOffsetDir(11,5.6)` по прямой в плане с высотой рельефа. `ApplySaveData`: `vanUp=Vector3.up`. Цвета чекпоинтов/маяков/терминала/флагов переведены в холодную лунную палитру.
- `PlayerRig`: аварийный возврат/выход из фургона используют `Vector3.up`; `RestoreFromSave` — `up=Vector3.up`. `VanRig` уже использует `LunarMath.Up`, поэтому физика и колёса без изменений работают на плоскости.
- `MainMenuController`: вместо сферы-Луны — плоская плита 260×220 м (верх y=2) с той же процедурной текстурой; подзаголовок и футер обновлены (v0.6.0).
- `PrototypeSetup.RunSelfTest` и `WorldSmokeTests` переведены на плоские проверки (высота Y, `SurfaceHeight(x,z)`), добавлена проверка протяжённости маршрута >300 м и ровной стартовой площадки.

### Проверка
- Unity SelfTest: `len=660.0 m, flatSpan=627.3, chunks=256, colliders=12, roadFlat=0.000`.
- PlayMode: **3/3** теста (сквозной, дверь/ступени/вождение, рюкзак/тело/руки/зеркала) — все проходят на плоской Луне.


---

## 20. v0.7.0 — тяжёлый индустриальный броневик, бронеокна, буря и радиация

### Новый визуал (`VanRig.BuildVisuals` переписан, логика не менялась)
- **Корпус:** закрытые борта/крыша; сохранены ключевые координаты: пол (верх 0.95), крыша (низ ~3.25), стойки A/B/C/D, дверной проём z 0.17…1.83, `SideDoor` (те же дочерние объекты и позиции), `Floor`, ступени, сиденья, столик, камбуз, шкафы, руль (`SteeringTilt`/`SteeringWheel`), камера (`(-0.68;2.72;2.12)`), руки водителя (`BuildDriveArms`), маршрут/физика. Добавлены подоконные/надоконные пояса `Sill*`/`Header*`, бронепалуба, нос, корма, сварные швы.
- **Материалы:** `ArHull`, `ArPlate`, `ArArmor`, `ArLight`, `ArAccent`, `ArHazard`, `ArDark`, `ArTire`, `ArMetal`, `ArBolt`, `ArWeld`, `ArInterior`, `ArPanel`, `ArSeat`, `ArGlass` (прозрачное стекло окон, alpha 0.16), `ArGlassFront` (alpha 0.07), `ArHeadlight`, `ArLed`, `ArTail`, `ArDeck`, `ArLampClosed`, `ArLampOpen`.
- **Стекло:** `RuntimeKit.Glass(key, color, alpha)` — URP Unlit: `_Surface=1`, `_Blend=0`, `_SrcBlend=SrcAlpha`, `_DstBlend=OneMinusSrcAlpha`, `_ZWrite=0`, `_SURFACE_TYPE_TRANSPARENT`, renderQueue Transparent, DepthOnly/DepthNormals off. `GlassPane(...)` создаёт куб со стеклом и выключает тени. Лобовое стекло прозрачное, поэтому обзор водителя не перекрыт.
- **Колёса:** `WheelRadius = 0.72`, `WheelOutset = 0.54`. В `LateUpdate` центр колеса: `hit.point + up*WheelRadius + transform.right * side * WheelOutset` (или `mount - up*(SuspensionRest-WheelRadius) + outset` в воздухе). Визуал: шина `Cylinder` (diameter 1.44, полуширина 0.26), 20 грунтозацепов `Tread`, боковые кольца `SidewallOut/In`, диски `RimDiscOut/In` (выступают из шины), синие кольца `RimRingOut/In` на x=±0.312, жёлтая ступица `HubCap` (полуширина 0.36), 6 болтов `Lug` на внешнем диске. Физика подвески от радиуса колеса не зависит.
- **Арки и подвеска:** `BuildFender` — 7 сегментов дуги радиуса 0.87 вокруг центра колеса (x=±1.64), болты, верхняя накладка, жёлтая полоса, швы. `BuildSuspension` + `UpdateSuspension`: для каждого колеса верхний рычаг `AxleArm`, нижний `LowerArm`, жёлтый `ShockBody`, `ShockRod` и 3 кольца `ShockRing`; шарниры `armPivot=(side*1.40,0.88,z+trail*0.74)`, `upper=(side*1.40,1.60,z+trail*0.86)` (trail = −1 для передних, +1 для задних), сегменты ставятся `SetArmSegment`; `UpdateSuspension()` вызывается в `LateUpdate` после расстановки колёс.
- **Сварные швы:** `WeldLine(parent,name,pos,size,euler,weld)` — полоса + капли; ось шва определяется по наибольшему измерению (X/Y/Z), диаметр капли — по двум поперечным размерам (`dropSize`), иначе вертикальные швы давали огромные шары. `AddBolt(...)` — короткий цилиндр-головка.
- **Зеркала:** `InteriorMirrorHousing (0;3.00;3.40)` 0.64×0.18×0.06, `MirrorLeft/RightHousing (±1.82;2.62;3.44)` 0.50×0.32×0.07, кронштейны `MirrorArmL/R` (±1.56;2.62;3.44) и растяжки `MirrorBraceL/R` (±1.52;2.42;3.44); в `BuildMirrors` экраны: (0;3.00;3.364) 0.56×0.14, (±1.82;2.62;3.399) 0.42×0.24 (UV по-прежнему развёрнуты по X).
- **Крыша:** `RoofDeck`/`RoofRib`/швы, `OrbitalPack` с жёлтыми полосами и двумя соплами `NozzleL/R` + `NozzleGlow`, выхлопные трубы `ExhaustL/R`, маяк `RoofBeacon`, антенна. Люка нет, оружия нет.

### Бронеокна (`ArmorWindow.cs`, `VanRig.BuildArmorWindow`)
- `Layers.Window = 13` (добавлен в `PrototypeSetup.SetupLayers`). Корень окна и объект `Shutter` имеют `BoxCollider.isTrigger = true` на слое Window; визуальные дочерние части — слой Van. После `RuntimeKit.SetLayer(gameObject, Layers.Van)` в конце `BuildVisuals` слой Window возвращается корню и шторке.
- Геометрия окна: корень `ArmorWindow_i` в локальной точке `(side*1.36, 2.37, zc)`, стекло `GlassPane` 0.022×0.78×(width−0.02), рама `FrameTop/Bottom/Front/Rear`, бронекороб `Housing` (y 2.71…3.34) с крышкой и жёлтой полосой, болты, сварной шов. Шторка `Shutter`: `ArmorPlate` 0.05×0.86×(width+0.02), рёбра, жёлтые полосы, центральная стойка, швы, замок, скоба, 4 болта; `ShutterClosedLocal = (side*0.062, 0, 0)`, `ShutterOpenLocal = (side*0.062, 0.74, 0)`; при открытии уезжает вверх в короб. Лампа `StateLamp` (красная/зелёная).
- Шесть окон: слева zc=2.50 (w=1.88), 0.125 (w=2.63), −2.60 (w=2.58); справа zc=2.685 (w=1.51), −0.56 (w=1.26), −2.60 (w=2.58). Порядок в `_armorWindows`: 0..2 левые, 3..5 правые.
- `ArmorWindow`: `IsOpen` (собственное состояние), `Toggle()`, `SetOpen(bool)`, `Update()` плавно двигает `Shutter.localPosition = Lerp(Closed, Open, smooth(_anim))` со скоростью 2.4/с, `RefreshLamp()` меняет материал индикатора. Коллайдеры — триггеры, на физику не влияют.
- `VanRig`: `ArmorWindows`, `WindowCount`, `OpenWindowCount`, `ClosedWindowCount`, `WindowRadiationFraction = open/total`.
- **Raycast:** `PlayerRig.FindAimedWindow()` — `Physics.Raycast(new Ray(_camera.transform.position, _camera.transform.forward), out hit, 6.5f, 1 << Layers.Window, QueryTriggerInteraction.Collide)` → `hit.collider.GetComponentInParent<ArmorWindow>()`. В `UpdateOnFoot` (после проверки входа) и `UpdateInVan` (после обновления камеры) при наличии `aimedWindow`: показывается `WindowPromptText`, по `GameSettings.Pressed(Interact)` вызывается `aimedWindow.Toggle()`; остальные взаимодействия (дверь/сиденье/мир) в этом кадре не срабатывают. Приоритет: окно → сиденье → дверь.

### Буря и радиация (`WorldBootstrap`, `PlayerRig.UpdateHealthAndStatus`, `GameUI.SetStormStatus`)
- `WorldBootstrap`: `StormActive`, `StormIntensity`; цикл: спокойно до 35 с → предупреждение за 5 с → буря 18 с → следующие 40 с спокойно. `ForceStorm(seconds)` запускает внеплановую бурю. `UpdateStorm(dt)` в `Update` (после проверки `_launching`): плавно меняет интенсивность (2.5 с вход, 3.5 с выход), тонирует солнце и `RenderSettings.ambientLight`, показывает тосты. `ResetStorm()` вызывается в `BuildExpedition`.
- `PlayerRig.UpdateHealthAndStatus`: `openWindows = Van.OpenWindowCount`, `radInside = inVan ? Clamp01(StormIntensity * WindowRadiationFraction) : 0`; `sealedInside = inVan && doorClosed && radInside <= 0.001`; при `radInside > 0` здоровье падает на `(helmet ? 4.5 : 7.5) * radInside * dt` даже в шлеме; при всех закрытых шторках `radInside=0` — реген +2 HP/с (если дверь закрыта). `UI.SetStormStatus(...)` показывает строку: при 0 открытых — «радиация в салоне: 0% · безопасно», иначе `open/total` и процент. `ToggleHelmetInVan` запрещает снимать шлем при `StormActive && OpenWindowCount > 0`.
- Тест `ArmoredWindows_Shutters_Raycast_Radiation_And_Storm`: 6 окон закрыты по умолчанию, коллайдеры-триггеры на слое Window; наведение+E открывает только окно 4 (остальные закрыты), затем окно 3 (два открытых, доля 2/6); повторное E закрывает окно 4 (окно 3 остаётся); закрытие всех → доля 0; `ForceStorm(25)`; вход в салон; при закрытых шторках HP=100; 2 открытых окна → HP падает (97.89 за 1.4 с), снятие шлема запрещено; после закрытия всех шторок HP восстанавливается до 100, шлем снять можно. Всего PlayMode-тестов: **4/4**.


---

## 21. v0.7.1 — модульный трап: независимые ступени, каскадное складывание и телескопические направляющие

- **Поля (`VanRig`):** `_stepRoots[3]` (`Step1..3`), `_stepDeployed[3]`, `_stepFolded[3]`, `_stepT[3]`, `_stairsPhase`, `_landingRoot`, `_railSections[6]`, `_railDeployed[6]`, `_railFolded[6]`, `StairStarts = {0.00, 0.25, 0.52}`, `StairEnds = {0.44, 0.73, 1.00}`. `_stepColliders` по-прежнему `[0]=Landing, [1]=Step1, [2]=Step2, [3]=Step3`. `_stepCollidersOn` удалён.
- **`BuildStairs`:** неподвижный `Landing` в `(1.46;0.925;1.0)` (верх 0.95); ступени `Step1..3` — `BuildStepSection(...)` в сложенных позициях `(1.46;0.8625;1.0)`, `(1.44;0.8025;1.0)`, `(1.42;0.7425;1.0)`; разложенные — `(1.80;0.6575;1.0)`, `(2.14;0.3875;1.0)`, `(2.48;0.1175;1.0)`. Зазор между пластинами в каскаде 0,015 м, верх Step1 ниже низа порожка (0,885 < 0,90). Направляющие: для `side 0..1`, `k 0..2` — секции `Rail{side}_{k}` длиной 0.56, сложенные `(1.40+k*0.02; 0.868-k*0.04; z)`, разложенные вдоль линии `A=(1.35;0.89;z)` с направлением `(0.84805; -0.52992)` (угол −32°) в точках `s = 0.27 + k*0.46`, `z = stepZ ± 0.70`; у внутренней секции жёлтый наконечник.
- **`BuildStepSection`:** создаёт пустой корень со своим `BoxCollider` (`size = widthX × thickness × widthZ`, `isTrigger = false`, слой `Step`) и дочерними `Plate` (куб), тремя `Grip` и `Nose` — геометрия и материалы (`HxStepAlu`, `HxStepGrip`, `HxStepNose`) совпадают с прежними.
- **`StairWindow(phase, index)`:** `Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,end,phase))`. Окна перекрываются: при открытии Step1 стартует сразу, Step2 с фазы 0.25, Step3 с 0.52; при закрытии (фаза убывает) Step3 уходит первым, Step2 подхватывает с 0.73, Step1 — с 0.44.
- **`UpdateStairsAnimation(dt)`:** `target = SideDoorClosed ? 0 : 1`, `_stairsPhase = MoveTowards(_stairsPhase, target, dt / (target > _stairsPhase ? 0.95 : 0.85))`, `_stepT[i] = StairWindow(_stairsPhase,i)`, `_stepsExtend = (_stepT[0]+_stepT[1]+_stepT[2])/3` (совместимость с тестами/логами).
- **`SyncStairs`:** корень трапа ставится строго в позу фургона (без монолитного сдвига); `_stepRoots[i].localPosition = Vector3.Lerp(_stepFolded[i], _stepDeployed[i], _stepT[i])`; направляющие — `Vector3.Lerp` позиции и `Quaternion.Slerp(identity, Euler(0,0,-32°), StairWindow(_stairsPhase,k))`; коллайдеры: `Landing` и `Step1` при `_stepT[0] > 0.86`, `Step2` при `_stepT[1] > 0.86`, `Step3` при `_stepT[2] > 0.86` (`SetStepCollider`).
- **`DoorOpenForEntry`:** `!SideDoorClosed && _doorOpen > 0.55 && _stepT[0] > 0.94 && _stepT[1] > 0.94 && _stepT[2] > 0.94`. `Teleport` сбрасывает `_stairsPhase = 0` и `_stepT[*] = 0`. В `Update` вместо `LunarMath.Damp(_stepsExtend...)` вызывается `UpdateStairsAnimation(dt)` перед `SyncStairs()`.
- **Тесты:** обновлён блок сложенного трапа в `Inventory_Cursor_...` (порожек на месте, каскад, зазоры 0.015, видимость снаружи, 4 коллайдера выключены) и тайминги в `Van_Door_...`/`ArmoredWindows_...` (полное раскладывание 0.95 с, закрытие 0.65 + 0.85 с); добавлен `Stairs_Fold_Sequence_And_Individual_Steps` — порядок фаз, коллайдеры, направляющие, обратное складывание. Итого 5/5 PlayMode-тестов.


---

## 22. v0.8.0 — большая фантазийная карта 1800 м

### `PlanetTerrain` (расширен)
- `RouteLength = 1800f` (передаётся из `WorldBootstrap.routeLength`; в `Start()` жёстко 1800, чтобы старое сериализованное значение сцены 650 не перекрывало карту). 451 точка с шагом 4 м; `BuildRoutePath`: усиление серпантинов `serp = 2.2` на s∈[360,760] и `1.98` на s∈[1020,1400], `heading = clamp(heading + yaw, -1.2, 1.2) * 0.986`.
- **Черты рельефа:** `_plateaus` (6 шт., `AddPlateau`), `_canyons` (3 шт., `AddCanyonAlong` + поперечный каньон на s≈890; глубины 23/27/19 м), `_ridges` (4 шт., `AddRidgeAlong`, высоты 13–19 м). `BaseHeight`: базовые холмы (±8 м) → плато (`Lerp(h, Top, w)`, w = 1 − Smooth(0.62R, R, d)) → каньоны (`h -= Depth*w`, w = 1 − Smooth(0.55*halfWidth, halfWidth, d)) → гребни (`h += Height*w`, w = 1 − Smooth(0.22*halfWidth, halfWidth, d)) → кратеры (12 крупных «героев» + 34 случайных).
- **Профиль дороги:** `ProfileS = {0,150,300,430,600,700,850,1020,1140,1280,1400,1550,1680,1800}`, `ProfileY = {12,11,3,-8,-10,1,15,17,4,-6,1,11,12,12}`; `ProfileHeight(s)` — SmoothStep между опорными точками; `RouteRadii[i] = ProfileHeight(i*4)` (перепад −10…+17 м, уклоны до ~11%).
- **Дорога и высоты:** `SurfaceHeight` = `BaseHeight` + выравнивание стартовой (10→26 м) и финишной (15→35 м) площадок + полка дороги (`RoadHalfWidth=4.5`, `RoadShoulder=6`, зона влияния 10,5 м). Для скорости построена сетка `_buckets` (ячейки 24×24 м, 3×3 соседние) — `NearestRouteFast`; `DistanceToRoute(world)` — публичный полный перебор для тестов/правил.
- **Чанки:** `Lod0Radius=128`, `Lod1Radius=320`, `ActiveRadius=640`, `ChunkSize=64`, LOD 32/16/8; при фокусе у старта ~316 чанков (12 с коллайдерами). В `BuildRoadAndPads` полотно поднято на 0.12 м над выровненной полкой, штрихи разметки — на 0.131 м (запас от LOD-сетки).
- **Текстура реголита:** `ApplyRegolithTexture` — фантазийная палитра: тёмные индиговые моря `(0.20,0.18,0.36)*tint`, лавандово-серый реголит `(0.43,0.42,0.62)*tint`, светло-сиреневые возвышенности `(0.80,0.74,0.91)*tint`, редкие бирюзовые/золотые крупинки; бесшовный `Tile(u,v)` из 4 сдвинутых копий Fbm.

### `WorldBootstrap`
- **Фантазийное небо (`BuildFantasySky`, `MakeSkyBand`, `MakeSkyRing`, `AddNebula`):** гигантская планета `Sky_GiantRinged` (направление (0.46;0.17;0.87), дистанция 9000, радиус 520, наклон Euler(16,0,−24)) с шаром, тремя цветными полосами-дисками и тремя кольцами; три туманности (`NebulaMagenta`, `NebulaCyan`, `NebulaViolet`) — квады 4800–6500 м на дистанции 11–12 тыс. м с процедурной RGBA-текстурой 128×128 и прозрачным URP Unlit (renderQueue 2850). Солнце тёплое розовато-белое (intensity 1.95), ambient `(0.19,0.17,0.31)`, заполняющий свет `(0.55,0.45,1.0)` intensity 0.36.
- **Чекпоинты:** `fractions = {0, .16, .32, .48, .64, .80, 1}` (7 шт.); `UpdateCheckpoints` ищет первый неактивный и активирует только его при расстоянии <11,5 м (игрок или фургон) — последовательный прогресс; `UpdateObjective` показывает номер следующего. `ActivateCheckpoint` и сохранение `checkpoints[]/lastCheckpoint` не изменились.
- **Почтоматы (`WorldMailbox`, `BuildPostalNetwork`):** `_mailboxes` (7 шт., по одному на `_checkpointArc[i]`): янтарный корпус на тумбе, щель, дисплей, эмблема, антенна, болты, маркер-ромбик; позиция взаимодействия `Pos` смещена к дороге. Письма: для i=0 прежнее письмо по тиру (`NoteM01/H01/A01`), далее 6 новых (`П-02…П-07`). `NearestMailbox`; `FootPrompt` → «E — открыть почтомат · письмо N»; `FootInteract` → `UI.ShowNote(...)`; `FireScanner`/`UpdateMarkers` подсвечивают маркеры почтоматов в радиусе 60 м. Обломок спутника остался на s=0.50L, lateral −17 м.
- **Ресурсы (`BuildPickups`, `SpawnPickup`):** лента каждые ~30 м по всей трассе (14 типов по кругу) + по одному у каждого чекпоинта. Боковое смещение: 20% на полотне/кромке (`0.85…1.85 м`), остальные на обочинах (`3.6…8.6` или `5.2…11.2 м`); проверка `Occupied` не даёт ставить ресурсы вплотную к почтоматам/маякам/терминалу/другим ресурсам; при занятости пробуется противоположная сторона/сдвиг. Всего 66 шт., максимум 11.12 м от оси дороги. Визуалы прежние (металл, лёд, доски, электроника, кристалл, полимеры).
- **Фантазийный декор (`BuildFantasyProps`):** 19 кристальных полей (каменный холм + 4–6 светящихся шардов, палитра cyan/violet/magenta/amber, emission), 14 скалистых шпилей (3 яруса Kenney-пород), 10 тёмных монолитов с светящимися рунами; всё вне полотна (≥11,5 м от оси), не на чекпоинтах.
- **Триггеры/логика:** `PlayerRig`/`VanRig` не менялись, кроме допуска высоты при авто-открытии двери (`lp.y > -3.2 && lp.y < 3.5` в `UpdateAutoDoor` и в зоне подсказки у ступеней), чтобы подход к трапу срабатывал на склоне/обочине, где грунт ниже фургона.
- **Тесты:** обновлён `PrototypeScene...` (последовательная активация чекпоинтов перед запуском), добавлен `BigMap_Route_Checkpoints_Mailboxes_Resources_And_FantasyAtmosphere`; всего 6/6 PlayMode-тестов. SelfTest: `len=1800.0 m, flatSpan=1488.5, hStart=12.0, chunks=316, colliders=12, roadFlat=0.000`.


---

## 23. v0.9.0 — система крафта и верстак в броневике

### `CraftingRecipe` (ScriptableObject)
- `Assets/Scripts/LunarVan/CraftingRecipe.cs`: `[CreateAssetMenu(menuName = "Lunar Van/Рецепт крафта")]`. Поля: `recipeId`, `displayName`, `description` (польза), `tier` (`RecipeTier.Component` / `RecipeTier.Equipment`), `iconId`, `sortOrder`, `resultCount`, `resultMaxStack`, `resultIsResource`, `ingredients[]` (`CraftIngredient { id, displayName, count }`). Метод `Configure(...)` используется редакторным генератором.
- Ассеты: `Assets/Resources/Prototype/Recipes/Recipe_*.asset` (8 шт.: Alloy, EnergyCell, Sealant, RepairKit, RadFilter, PowerBattery, Beacon, OxygenTank). Создаются/обновляются `PrototypeSetup.CreateRecipeAssets()` (меню **Lunar Van → Создать ассеты рецептов крафта**, вызывается из `SetupAndTest`, `CreateSceneMenu`, `BuildWindows`). Новые рецепты добавляются в инспекторе и подхватываются без правок кода.

### `CraftingSystem` (MonoBehaviour на объекте WorldBootstrap)
- Создаётся в `WorldBootstrap.Start()` после первой экспедиции: `Crafting = gameObject.AddComponent<CraftingSystem>(); Crafting.Initialize(this, Inventory, UI, Van);`. Ссылка доступна как `WorldBootstrap.Crafting`.
- `LoadRecipes()`: `Resources.LoadAll<CraftingRecipe>("Prototype/Recipes")`, сортировка по `(tier, sortOrder)`; при отсутствии ассетов — встроенный резервный набор `CreateRuntimeFallbackRecipes()`.
- `Initialize(...)`: строит `CraftingPanel` на дочернем объекте `CraftingUI` (тот же Canvas-родитель, что и `GameUI`), назначает `GameUI.Crafting = panel` (отсюда `GameUI.CraftOpen`), создаёт `AudioSource` + процедурный клип `BuildCraftClip()` (0,95 с: гул, три металлических удара, сигнал готовности) на `Van.WorkbenchTransform`.
- `Open()`: закрывает рюкзак/записку/карту, показывает окно, освобождает курсор, запоминает `_openedFrame` (чтобы E в кадре открытия не закрыл окно). `Close()`: скрывает окно, возвращает `Cursor.lockState = Locked; Cursor.visible = false`, при Esc ставит `CraftingSystem.EscConsumedFrame = Time.frameCount` (чтобы `PauseMenu` не открыл паузу тем же нажатием). `ForceClose()` вызывается из `GameUI.CloseAllModals()` (перелёт).
- `StartCraft(recipe)`: проверки `CanAfford` → `HasSpaceFor` → `Inventory.Remove(...)` по каждому ингредиенту → `_crafting = true`, `_craftDuration = 0.9f`, `Van.SetWorkbenchCrafting(true)`, `PlayOneShot(_craftClip)` (громкость `GameSettings.SfxVolume`). `Update()` ведёт `_craftTimer += Time.unscaledDeltaTime`; по достижении длительности `FinishCraft()` кладёт результат в инвентарь (`Inventory.Add`), выключает анимацию, показывает тост «Скрафчено: …», обновляет HUD/рюкзак. Закрытие окна — по `GameSettings.Pressed(GameAction.Interact)` или `Keyboard.current.escapeKey.wasPressedThisFrame` (кроме кадра открытия). Сборка продолжается, даже если окно закрыли.
- Публичное состояние: `Recipes`, `Selected`, `ActiveRecipe`, `IsOpen`, `CraftingInProgress`, `Progress01`, `CraftDuration`, `LastCrafted`, `CraftedCount`, `RecipesOfTier`, `CountAffordable`, `Select`, `StartCraftSelected`, `StartCraft`.

### `CraftingPanel` (MonoBehaviour, отдельный Canvas sortingOrder 150)
- `Build(CraftingSystem)`: Canvas `ScreenSpaceOverlay` + `CanvasScaler` (1920×1080, match 0.5). Панель 1680×960: заголовок «ВЕРСТАК · КРАФТ-ТЕРМИНАЛ», сводка рюкзака, вкладки `СПИСОК КРАФТОВ / РЕЦЕПТЫ` и `РАБОЧИЙ СТОЛ`, каталог, правая панель, нижняя подсказка, кнопка «ЗАКРЫТЬ».
- Каталог: `AddGroup`/`AddCard` — группы «Уровень 1 · Компоненты» и «Уровень 2 · Снаряжение экспедиции», карточки 498×122 в два столбца (`CardView`: фон-кнопка, иконка 66×66, название 17 px, описание 13 px, «в рюкзаке: N», до 4 чипов ингредиентов: иконка 26×26 + текст «есть/нужно» 15 px). Клик по карточке → `CraftingSystem.Select`.
- Правая панель: иконка 96×96, имя 24 px, уровень, описание, до 4 строк «Требуется» (иконка 28, имя, `есть/нужно`), плашка результата, кнопка `СКРАФТИТЬ` 534×66, статус, полоса прогресса (заполнение = `RectTransform.anchorMax.x`, т.к. `Image.Type.Filled` без спрайта не работает), подпись прогресса.
- `RefreshUI()` вызывается при `Show`, `Select`, изменениях и каждый кадр сборки: красит вкладки, пересчитывает «есть/нужно» (зелёный `Green` при `have >= need`, красный `Red` иначе), подсвечивает выбранную карточку (`SlotSel`), обновляет правую панель, доступность кнопки (`interactable = affordable && space && !crafting`), статус, прогресс и вкладку «Рабочий стол».
- Диагностические свойства для тестов: `CardCount`, `CardRecipe`, `CardName`, `CardDesc`, `CardIconReady`, `CardIngredientText/Color`, `CardBackground`, `CatalogVisible`, `WorkspaceVisible`, `CatalogTabButton`, `CraftButton`, `StatusText/Color`, `ProgressText/Fill`, `DetailName`, `DetailIconReady`, `DetailIngredientText/Color`.

### `VanRig.BuildWorkbench` — 3D-верстак
- Вызывается из `BuildVisuals` после `CargoLatch`. Корень `Workbench` — дочерний `Visual` (едет вместе с броневиком), локально `(1.00; 0.95; −1.50)` (пол салона, правая стена, между грузовым шкафом и задним сиденьем). Габарит ≈ 0.54×1.42×1.34 м.
- Детали: 4 ножки, тумба `Cabinet`, 3 ящика (`DrawerFront/Handle/Tag`), ниша с канистрой, `Top` + `TopEdge` + жёлтые маркеры, `Backboard`, `MonitorFrame/MonitorScreen/MonitorGlyph0..3/MonitorStand/MonitorLed` (экран — `WbScreen` с emission `(0.22, 1.0, 1.45)`), инструменты на щите (`ToolWrench*`, `ToolHammer*`, `ToolScrewdriver*`, `ToolPliers*`), `Keyboard` + 18 янтарных клавиш, `Tray` с кристаллами, `LooseWrench*`, `LooseScrewdriver*`, `UnderTopLed`, `WorkbenchLight` (Point, range 2.4, intensity 0.85, цвет `(0.55, 0.88, 1)`), скрытая `CraftSpark`.
- Интерактив: `root.layer = Layers.Workbench (14)` (после `RuntimeKit.SetLayer(transform.gameObject, Layers.Van)` в конце `BuildVisuals` слой верстака восстанавливается), `BoxCollider` (trigger, center `(0; 0.70; 0)`, size `(0.66; 1.42; 1.34)`), компонент `Workbench` с `AimLocalOffset = (-0.12; 1.04; -0.16)`. `Layers.Workbench = 14` добавлен в `RuntimeKit.Layers` и `PrototypeSetup.SetupLayers` («Workbench»).
- Анимация: `SetWorkbenchCrafting(bool)` включает `CraftSpark` и `_wbCrafting`; `UpdateWorkbenchAnimation(dt)` в `VanRig.Update` (после `SyncStairs`) двигает искру по столешнице и пульсирует `WorkbenchLight.intensity` (0.85 + 1.3·pulse). Публично: `WorkbenchTransform`, `Workbench`.

### `PlayerRig` — взаимодействие
- `FindAimedWorkbench()`: `Physics.Raycast` из камеры по маске `1 << Layers.Workbench`, дистанция 3.4 м, `QueryTriggerInteraction.Collide`, возвращает `hit.collider.GetComponentInParent<Workbench>()`.
- `UpdateInVan`: приоритет взаимодействий — верстак → бронеокно → сиденье водителя → дверь. При наведении на верстак: `UI.ShowPrompt($"{key} — открыть верстак: крафт и рецепты")`, по E — `World.Crafting.Open()`.
- `Update`: ветка `if (UI.CraftOpen)` после записки — скрывает подсказку, блокирует обзор/движение/действия, продолжает `UpdateHealthAndStatus(dt)`; закрытие E/Esc обрабатывает `CraftingSystem.Update`.
- `GameUI`: поле `Crafting`, свойство `CraftOpen => Crafting != null && Crafting.IsOpen`; `CloseAllModals` вызывает `Crafting.Hide()`; `SetInventoryOpen`/`ShowNote`/`ShowMap` не открываются поверх крафта. `PauseMenu.Update` не открывает паузу, если `UI.CraftOpen` или `CraftingSystem.EscConsumedFrame == Time.frameCount`.

### `Inventory` — новые методы
- `Count(id)` — сумма по 20 слотам и 5 быстрым; `Remove(id, count)` — списывает сначала из рюкзака, затем из быстрых слотов (всё или ничего); `CanAfford(recipe)`; `HasSpaceFor(id, count, maxStack)` — проверка места под результат в основном рюкзаке.

### Арт и тесты
- 8 новых PNG-иконок 128×128 в `Assets/Resources/Prototype/Icons/` (`alloy`, `energy_cell`, `sealant`, `repair_kit`, `rad_filter`, `power_battery`, `beacon`, `oxygen_tank`), сгенерированы процедурно (без сторонних ассетов).
- PlayMode-тест `Crafting_Workbench_Raycast_UI_Recipes_Chain_And_Close` + хелперы `CaptureCanvas`, `FindCard`, `CraftByClick`. Всего **7/7** тестов.


---

## 24. v0.10.0 — экипировка, кислород, фильтр от радиации и кристаллы

### `Equipment.cs` + `Inventory`
- `EquipmentSlot { Head=0, Jacket=1, Pants=2, Shoes=3, Backpack=4 }`; `EquipmentRules`: `StarterIds/StarterNames` (`helmet`, `jacket`, `pants`, `shoes`, `o2_pack`), `SlotForItem(id)` (`oxygen_tank` тоже принимается в слот рюкзака), `Accepts(slot,id)`, `ExpectedId`, `SlotLabel` («1 · ГОЛОВА» … «5 · РЮКЗАК + O₂»), `SlotName`, `IsBackpack(id)`.
- `Inventory`: `ItemStack[] Equipment` (5), конструктор добавляет стартовый комплект в основные ячейки (после металлолома/льда/досок: слоты 4–8), `EquipStarterGear()` переносит его в слоты; `FindSlot(id)`, `EquippedId(slot)`, `HasEquipped(slot,id)`, `TryEquipFromSlot(mainIndex, equipSlot)` (обмен с занятым слотом), `TryUnequip(equipSlot, out removed)` (в первую свободную ячейку), `ForceEquip` (для загрузки сохранения).

### `PlayerBody`
- Группы визуала: `_helmetRoot` (шлем, визор, полоса, фонари) и `_bareHeadRoot` (лицо, волосы, уши) внутри `_headRoot`; `_jacketParts` (внешняя оболочка куртки, воротник, нагрудная панель, полоса, молния, наплечники, карманы); `_pantsParts` (накладки бёдер/голеней и оранжевые полосы, крепятся к пивотам ног и двигаются при ходьбе); `_shoesParts` (`Boot`/`BootToe` обеих ног); `_backpackParts` (рюкзак, LED, два баллона с колпачками).
- `SetEquipment(helmet, jacket, pants, shoes, backpack)` (кэширует состояние), `ApplyEquipment()` (голова видна только не в первом лице; `_helmetRoot`/`_bareHeadRoot` по флагу шлема; остальные группы по флагам), `SetFirstPerson` вызывает `ApplyEquipment`. Диагностика: `HelmetVisualActive`, `BareHeadVisualActive`, `JacketVisualActive`, `PantsVisualActive`, `ShoesVisualActive`, `BackpackVisualActive`.

### `PlayerRig` — выживание и действия с экипировкой
- Поля: `_oxygen` (0..100), `_filterHost` (0 нет / 1 прямо / 2 шлем / 3 рюкзак), `_filterCharge` (0..100), флаги предупреждений; свойства `Oxygen`, `OxygenPercent`, `FilterHost`, `FilterCharge`, `FilterActive`, `HelmetEquipped`, `JacketEquipped`, `BackpackEquipped`; `OxygenPerCrystal = 45f`.
- `SpawnAt`: `_oxygen = 100`, сброс фильтра, `EnsureSuitOn()` (надевает недостающие стартовые предметы из рюкзака; для рюкзака предпочитает `oxygen_tank`), `_helmetOn = HelmetEquipped`.
- `CanRemoveGearNow()` — `Mode` InVan/Driving, `Van.SideDoorClosed`, и не `(StormActive && OpenWindowCount > 0)`.
- `ToggleHelmetInVan()`: снятие/надевание через слот головы (`Inventory.TryUnequip` / `TryEquipFromSlot`), синхронизация `_helmetOn`, `RefreshEquipmentUI()`; старые проверки двери/шторок и тексты сохранены. На пешем ходу H надевает шлем из рюкзака (`TryEquipFromSlot`) или пишет «Шлема нет в рюкзаке».
- `TryEquipFromInventory(mainIndex, equipSlot)`, `TryUnequipEquipment(equipSlot)` (проверка `CanRemoveGearNow`, при снятии шлема `_helmetOn=false`, отсоединение фильтра от снятого носителя: `DiscardFilter`), `TryInsertFilterIntoSlot(equipSlot)` (0 или 4; нужен надетый шлем/рюкзак; `Inventory.Remove("rad_filter",1)`, `_filterHost=2/3`, `_filterCharge=100`), `TryUseFilterDirect()` (`_filterHost=1`), `TryRefuelFromCrystal()` (нужен рюкзак, `_oxygen < 99.5`, `Inventory.Remove("crystal",1)`, `+45` с ограничением 100), `UseInventoryItem(mainSlot, rightClick)` — единая точка для ПКМ/кнопки (кристалл → заправка, фильтр → прямое использование, снаряжение → надеть). `RefreshEquipmentUI()` обновляет тело (`_body.SetEquipment`), HUD и открытый рюкзак.
- `UpdateHealthAndStatus(dt)`: `stormLeak = StormActive && openWindows > 0`; `cabinSealedForO2 = inVan && doorClosed && !stormLeak`; `o2Draining = _helmetOn && !cabinSealedForO2`; расход `O2DrainPerSecond = 100/480 ≈ 0.20833 %/с` (v0.47: ровно 8 минут стоя/шагом), `×1.25` в беге (`≈0.26042 %/с`, ≈6.4 мин) и `×0.75` для `oxygen_tank` (`O2DrainPerSecondImproved`) при надетом баллоне; при `!hasBackpack || _oxygen <= 0` — `-3 HP/с`; предупреждения при `<15%` и `0%`. `hasJacket = HasEquipped(Jacket,"jacket")`; `suitSealed = _helmetOn && hasJacket`; `exposed = !suitSealed && !sealedInside` → `-2 HP/с`. Фильтр: при `filterWorks && radInside > 0.001` → `radEffective = 0`, `_filterCharge -= 10 * radInside * dt`; при нуле `_filterHost=0`, тост, обновление UI. Без фильтра урон `(_helmetOn ? 4.5 : 7.5) * (hasJacket ? 1 : 1.35) * radEffective * dt`. Вызывает `UI.SetStatus(..., hasJacket)`, `UI.SetStormStatus(..., filterWorks, _filterCharge)`, `UI.SetOxygen(...)`.
- `CapturePlayerSave` / `RestoreFromSave` + `RestoreEquipmentAndSurvival(ps)`: `hasEquipment`, `equipment[]`, `oxygen`, `filterCharge`, `filterHost`; старые сохранения (`hasEquipment=false`) — стартовый комплект и полный баллон. `RespawnRoutine` восстанавливает кислород минимум до 50%, сбрасывает фильтр, вызывает `EnsureSuitOn()`.

### `GameUI`
- HUD: панель `OxygenPanel` (слева снизу над статусом): `_oxygenText` («КИСЛОРОД · БАЛЛОН N% · РАСХОД · ФИЛЬТР N%» / «БАЛЛОН НЕ НАДЕТ»), `_oxygenFill` (ширина = `anchorMax.x`). `SetOxygen(percent, hasBackpack, draining, filterActive, filterCharge)`. `SetStatus(..., jacketOn)` добавляет «⚠ БЕЗ КУРТКИ». `SetStormStatus(..., filterActive, filterCharge)` показывает «радиация N% нейтрализуется фильтром · заряд фильтра: N%».
- Рюкзак: панель 1580×820; основная сетка 5×4 сжата (198×106, шаг 212/120, x=30..1076, y=126..594); быстрые слоты 198×62 (низ 70); **колонка экипировки** x=1084, ширина 150, высота 106, шаг 112 (y=128…682) — слева от рамки превью (`CharacterFrame` 312×600, top-right (-24,-126)); рамка превью и `_previewBody` сохранены. Слоты: подпись, иконка 44, имя (для рюкзака сокращённое), нижняя строка `Extra` (O₂/фильтр), у слота 5 — `O2BarBg/O2BarFill`. Внизу: `_invInfo`, контекстная кнопка `_useButton` (создаётся неактивной, подпись меняется `UiWidgets.SetButtonLabel`: «ИСПОЛЬЗОВАТЬ ФИЛЬТР» / «ЗАПРАВИТЬ БАЛЛОН» / «НАДЕТЬ»), подсказка, футер.
- Обработчики: `OnMainSlotClicked` (выбор), `OnMainSlotRightClicked` → `Player.UseInventoryItem(i,true)` (через `UiRightClick`), `OnEquipSlotClicked(slot)` (фильтр + Head/Backpack → `TryInsertFilterIntoSlot`; кристалл + Backpack → `TryRefuelFromCrystal`; выбран предмет → `TryEquipFromInventory`; без выбора занятый слот → `TryUnequipEquipment`), `OnUseButtonClicked` → `Player.UseInventoryItem(selected,false)`. `RefreshInventoryUI` обновляет слоты, шкалу O₂, превью (`_previewBody.SetEquipment(...)`), подписи/доступность кнопки.
- `UiWidgets.MakeButton`: `onClick` подписывается всегда (раньше — только если `interactable=true` при создании; из-за этого кнопка, включённая позже, не срабатывала).

### `WorldBootstrap` и сохранение
- `Start`: `Inventory.EquipStarterGear()`; `BuildExpedition`: `UI.Player = Player`.
- `BuildPickups`: секция 3 — друзы кристаллов каждые ~64 м (s≈46…1780, |lat| 4,8–9,0 м, обход `Occupied`), `SpawnPickup` для `crystal`: `CrystalRock` (каменное основание), `CrystalA..D`, `CrystalGlow` (светящийся ореол без теней), материалы `PickCrystal` / `PickCrystalGlow` с emission. Итого 37 кристаллов (друзы + лента), максимум 11,12 м от оси.
- `SaveSystem`: `PlayerSave` + `hasEquipment`, `equipment`, `oxygen=100`, `filterCharge`, `filterHost`; `PackEquipment` / `UnpackEquipment` (через `ForceEquip`).
- `PrototypeSetup.CreateRecipeAssets` / `CraftingSystem` fallback: `rad_filter` — `resultMaxStack = 5`, описание «нейтрализует радиацию в бурю, расходуя ресурс».
- Иконки: `helmet`, `jacket`, `pants`, `shoes`, `o2_pack` (128×128 PNG, сгенерированы процедурно).
- Тест: `Survival_Equipment_Oxygen_Filter_And_Crystals` (PlayMode, 8/8 всего).


---

## 25. v0.11.0 — HUD жизнеобеспечения, `HealthSystem`, датчик бури и респаун

### `HealthSystem` (`Assets/Scripts/LunarVan/HealthSystem.cs`)
- Класс `HealthSystem` (не MonoBehaviour) создаётся в `PlayerRig.InitHealthAndAudio()`: `Health = new HealthSystem(this)`, `Health.OnDied` пробрасывается в `PlayerRig.OnPlayerDied` (+ `LastDeathCause`). Основные поля игрока `_hp`, `_oxygen`, `_filterHost`, `_filterCharge`, `_helmetOn` объявлены `internal` и являются хранилищем; `internal`-поля по-прежнему видны тестам через рефлексию (`BindingFlags.NonPublic`).
- Константы: `MaxHp=100`, `CriticalRadiationThreshold=0.25`, `RadiationTickInterval=1.0`, `O2FullTankSeconds=480`, `O2DrainPerSecond=100f/480f≈0.20833`, `O2SprintMultiplier=1.25`, `O2DrainPerSecondSprint≈0.26042`, `O2ImprovedTankFactor=0.75`, `O2DrainPerSecondImproved≈0.15625`, `SuffocationDamagePerSecond=6`, `VacuumDamagePerSecond=4`, `RegenPerSecond=1.5`, `OutdoorRadiationFactor=0.55`, `FilterDrainPerSecond=10`, `LowHpThreshold=0.25`.
- `Tick(dt)` (вызывается из `PlayerRig.UpdateHealthAndStatus`):
  1. **Радиация:** `radInside = inVan ? StormIntensity × WindowRadiationFraction : 0` (в спокойную погоду 0); `radOutside = !inVan ? StormIntensity × 0.55 : 0`; `radRaw = inVan ? radInside : radOutside`. `safe = inVan && doorClosed && (openWindows == 0 || (!StormActive && StormIntensity <= 0.001))`. `RadiationLevel` — сглаженный RAD для HUD: растёт к `safe ? 0 : radRaw` со скоростью 0.9/с, спадает 0.18/с (+0.06/с в safe), т.е. в безопасной зоне плавно уходит в 0; `RadiationRaw = radRaw`.
  2. **Фильтр:** `filterWorks = _filterHost != 0 && _filterCharge > 0`; при `radRaw > 0.001` — `radEffective = 0`, `_filterCharge -= 10 × radRaw × dt`; при нуле `_filterHost = 0`, тост, `RefreshEquipmentUI()`.
  3. **Кислород:** `stormLeak = StormActive && openWindows > 0`; `cabinSealedForO2 = inVan && doorClosed && !stormLeak`; `draining = _helmetOn && !cabinSealedForO2`; при надетом рюкзаке `_oxygen -= (improved ? 0.45 : 0.60) × dt`. `noO2 = draining && (!hasBackpack || _oxygen <= 0)`; `suitSealed = _helmetOn && hasJacket`; `vacuum = !suitSealed && !safe`.
  4. **Удушье/вакуум:** `suffDps = (noO2 ? 6 : 0) + (vacuum ? 4 : 0)`; `_hp -= suffDps × dt`; `LastDamageCause = noO2 ? Suffocation : Vacuum`; раз в 0.9 с — `RegisterDamage(...)` (вспышка/событие), `SuffocationTicks++`, `PlayerRig.PlaySuffocationCue(noO2)`.
  5. **Радиационный урон:** `radHazard = radEffective > 0.25`; при опасности `_radTickTimer += dt`, каждые 1.0 с — `dmg = (helmet ? 7 : 11) × (hasJacket ? 1 : 1.35) × radEffective`, `_hp -= dmg`, `RadiationTicks++`, `RegisterDamage(Radiation, dmg)`, `PlayerRig.PlayRadiationTick()`.
  6. **Безопасная зона:** если `safe` и `0 < _hp < 100` — `_hp += 1.5 × dt`; таймеры урона сбрасываются.
  7. **Эффекты/события:** `DamageFlash` затухает (`-2.2/с`), `SuffocationPulse = 0.5 + 0.5·sin(unscaledTime·7)` при удушье, `OnEnteredSafeZone`/`OnLeftSafeZone` при смене `safe`.
  8. **HUD:** `UI.SetHealth(_hp)`, `UI.SetStatus(...)`, `UI.SetOxygen(...)`, `UI.SetRadiation(RadiationLevel, radHazard, filterWorks, _filterCharge, _filterHost, 0.25)`, `UI.SetHudEffects(DamageFlash, Suffocating ? 1 : 0, noO2)`, `UI.SetStormStatus(...)`.
  9. **Гибель:** при `_hp <= 0 && !_player.IsRespawning` — `DeathCount++`, `LastDeathCause`, `OnDied?.Invoke(cause)`, `_player.OnHealthDepleted(cause)` → `StartCoroutine(RespawnRoutine(cause))`.
- `ResetState()` / `NotifyRespawn()` сбрасывают RAD, таймеры, флаги и эффекты (история смертей сохраняется).
- События: `OnDamaged(DamageCause, float)`, `OnDied(DamageCause)`, `OnEnteredSafeZone`, `OnLeftSafeZone`. Публичное состояние: `RadiationLevel`, `RadiationRaw`, `RadiationHazard`, `FilterWorking`, `InSafeZone`, `Suffocating`, `VacuumExposed`, `DrainingOxygen`, `StormLeak`, `DamageFlash`, `SuffocationPulse`, `LastDamageCause`, `LastDeathCause`, `SuffocationTicks`, `RadiationTicks`, `DeathCount`.

### `PlayerRig`
- `Health`, `OnPlayerDied`, `IsRespawning`, `LastDeathCause`, `DeathCount`; `InitHealthAndAudio()` создаёт `HealthSystem`, `AudioSource _sfx` (2D) и процедурные клипы `_suffClip` (`BuildSuffocationClip`, 0.9 с: шумовые вдохи, пульс 62 Гц, зуммер 620 Гц) и `_radClip` (`BuildRadiationClip`, 0.3 с: щелчки Гейгера). `PlaySuffocationCue(noO2)`, `PlayRadiationTick()`.
- `UpdateHealthAndStatus(dt)` → `Health.Tick(dt)`. `SpawnAt` и `RestoreEquipmentAndSurvival` вызывают `Health.ResetState()`.
- `RespawnRoutine(DamageCause cause)`: `_respawning = true`, тост по причине, `FadeTo(1, 0.9)`, пауза 0.8, `_hp = 50`, `_oxygen = 100`, фильтр сброшен, `EnsureSuitOn()`, `_helmetOn = HelmetEquipped`; точка — `World.TryGetCheckpointRespawn(out pos, out fwd)` (последний активный чекпоинт, центр дороги у него), иначе справа от фургона (`+right·2.8 м`, высота рельефа), иначе `_spawnPos`; `Planet.Refresh(pos)`, `Health.NotifyRespawn()`, `FadeTo(0, 1.0)`, `_respawning = false`.
- `RefreshEquipmentUI()` стал `public` (вызывается из HealthSystem при исчерпании фильтра).

### `WorldBootstrap`
- Буря: `StormWarningLead = 45f`, `StormDuration = 18f`, `StormCalmAfter = 15f`; `ResetStorm`: `_nextStormAt = 55f` (10 с покоя + 45 с предупреждения). `UpdateStorm`: тост-предупреждение при `until <= 45`, буря при `until <= 0` (`_stormTimeLeft = 18`), после бури `_nextStormAt = _expeditionTime + 45 + 15`. В конце `UpdateStorm` — `UI.SetWeather(StormActive, StormWarning, SecondsUntilStorm, _stormTimeLeft, StormIntensity)`.
- Свойства: `ExpeditionTime`, `SecondsUntilStorm`, `StormTimeLeft`, `StormWarning`, `StormPhase` (0/1/2). `ForceStorm(seconds)` без изменений (минимум 1 с).
- `TryGetCheckpointRespawn(out pos, out forward)`: последний индекс с `_checkpointOn[i] == true`; `s = _checkpointArc[idx]`; `pos = RouteOffsetDir(s, 0) + SurfaceHeight + 0.08`, `forward = RoadForwardAt(s + 6)`.

### `GameUI` — HUD
- `BuildHud`: первыми создаются полноэкранные `LowHealthVignette` (процедурный спрайт `BuildVignetteSprite`: 128×128, прозрачный центр, нарастание к краям с 0.64 радиуса) и `DamageFlash` (`MakeFullscreenOverlay`, `raycastTarget=false`). Затем objective, crosshair, hint, prompt (поднят на y=252, чтобы не перекрывать панель жизнеобеспечения).
- Панель жизнеобеспечения: `_oxygenPanel = UiPanel("VitalsPanel", … 620×214, pos (28,26))` (имя поля сохранено для совместимости). Внутри снизу вверх: статус `_status` (y 6..30), строка фильтра `_hudFilterRoot` (y 34..66; скрыта, пока фильтр не активен), RAD-строка (y 74..100: label, `_hudRadFill` с отметкой 25% `RadCriticalMark`, `_hudRadText`), O₂-строка (y 114..150: `_hudO2Icon`, `_oxygenText`, `_oxygenFill`), HP-строка (y 150..184: label, `_hudHpValue`, `_hudHpFill`, `_hudHpPercent`), заголовок (y 190..208), бирюзовая линия + оранжевый акцент + боковая линия. Хелперы: `HudRect`, `HudText`, `HudIcon`, `HudBar`, `SetBarFill` (ширина через `anchorMax.x`), `TransparentHit`.
- Датчик погоды: `WeatherPanel` (top-right, (-28,-112), 440×60): `_weatherBg`, `_weatherDot`, `_weatherTitle` «АТМОСФЕРА · ДАТЧИК БУРИ», `_weatherText`. `SetWeather(stormActive, warning, secondsUntilStorm, stormTimeLeft, intensity)`: режим 0 — «ЯСНО · до бури N с» (бирюзовый, ровный), 1 — «⚠ ШТОРМ ЧЕРЕЗ N с · ЗАКРОЙТЕ ШТОРКИ» (янтарный), 2 — «⚠ ПЛАНЕТАРНАЯ БУРЯ · осталось N с» (красный).
- Методы: `SetHealth(hp)` (полоса/число/процент, цвет по уровню), `SetStatus(…, jacketOn)` (строка статуса/предупреждения, в норме — «✓ СКАФАНДР ГЕРМЕТИЧЕН · зона»), `SetOxygen(…)` (текст без фильтра, мигание при ≤15%, `_hudO2Low`, `_hudNoO2` из `SetHudEffects`), `SetRadiation(level, hazard, filterActive, filterCharge, filterHost, threshold)` (полоса RAD, подпись «норма/внимание/ОПАСНО», показ и заполнение строки фильтра с подписью хоста), `SetHudEffects(damageFlash, suffocation, noO2)`.
- `Update()` → `UpdateHudAnimations()` (unscaled-время): при HP<25% — пульс красной шкалы/числа/процента и красная виньетка `0.12 + 0.12·pulse`; при удушье — сиренево-фиолетовая виньетка `(0.08 + 0.12·pulse)·suffocation`; `_damageFlash` — красная вспышка `alpha = damageFlash·0.20`; мигание O₂ при низком остатке/нуле; мигание датчика погоды в режимах 1/2 (`_hudWarnAlpha = 0.42 + 0.58·blink`, меняет alpha текста/светодиода и яркость фона). Состояние для тестов: `_hudHp01`, `_hudSuffocation`, `_hudFilterRoot/_hudFilterText/_hudFilterFill`, `_weatherMode`, `_weatherText`, `_vignette`, `_damageFlash`.

### Тесты
- Новый PlayMode-тест `Hud_Health_Oxygen_Radiation_StormTimer_And_Respawn`; в `Survival_Equipment_Oxygen_Filter_And_Crystals` проверка HUD фильтра переведена на `_hudFilterRoot/_hudFilterText`. Всего **9/9**.


---

## 26. v0.12.0 — оптимизация окружения и пресеты качества

### `EnvironmentQuality.cs`
- `EnvQualityProfile` (struct) — параметры пресета: `TerrainLod1Radius`, `TerrainActiveRadius`, `TerrainLod1Res`, `TerrainLod2Res`, `SmallDecorDistance`, `LargeDecorDistance`, `DecorDensity`, `LodBias`, `MeshDetailLevel`, `ShadowQuality`, `ShadowCascades`, `ShadowResolutionLevel`, `ShadowDistance`, `PixelLightCount`, `SmallDecorShadows`, `SoftShadows`, `PointLightsLevel`, `StormParticlesMax`, `StormParticleRate`, `StormFogDensity`, `StormFogMode`, `PostFx`, `BloomIntensity`, `VignetteIntensity`, `OcclusionInterval`, `OcclusionMinDistance`.
- `EnvironmentQuality`: статические профили `Low / Medium / High / Ultra` (`Profiles[0..3]`), `Tier => Mathf.Clamp(GameSettings.QualityIndex, 0, 3)`, `Current`, `Get(index)`.
- `DecorTag : MonoBehaviour`: `Kind` (0 мелкий / 1 крупный), `DistanceScale`, `DensityRank` (0..1; `1` — объект не зависит от плотности; флора получает ранг `((fi*37)%100)/100`), `DetailChildNames` (имена деталей, скрываемых на упрощённом LOD).

### `WorldQualityManager` (компонент на `WorldBootstrap`, создаётся в `Start` после `Crafting.Initialize`)
- `Initialize(world)`: подписка `GameSettings.OnQualityChanged += OnQualityChanged`, `EnsureStormFx()`, `EnsurePostFx()`, `OnWorldRebuilt(world.GeneratedRoot)`.
- `OnWorldRebuilt(root)`: очистка списков, для каждого прямого ребёнка `_worldRoot` с `DecorTag` — `RegisterDecor`, поиск дочерних `Light` с именами `CrystalLight` / `CrystalLightMinor` / `CheckpointLight` / `BeaconLight`, `ApplyPreset(true)`. Вызывается из `WorldBootstrap.BuildExpedition` в конце (после перелёта) и из `Initialize`.
- `RegisterDecor`: `ReplaceMeshCollidersWithPrimitives` → `GetComponentsInChildren<Collider>` (но не трогает их), кэш `Renderer[]`, пометка `IsDetail[]` по `DetailChildNames` (подъём по родителям), центр по AABB рендереров, `MarkStaticTree`, для `Flora_*` — `FloraTotal++`, тень мелкого декора изначально Off (включается в `ApplyPreset`).
- `ApplyPreset(force)`: `Planet.SetQuality(profile)`; включение декоративных огней (`PointLightsLevel` 0 — все off, 1 — `Importance == 0`, 2 — все); `shadowCastingMode` мелкого декора (`SmallDecorShadows`); `ParticleSystem.main.maxParticles` и `noise.enabled`; активация `QualityPostFx` и параметров Bloom/Vignette; `UpdateStormFx`; `EvaluateDecor(true)`.
- `EvaluateDecor`: для каждого объекта `dist`, `far = (Kind==0 ? Small : Large) * DistanceScale`, `mid = far * (0.42 + 0.13 * MeshDetailLevel)`; `densityHidden = DensityRank < 0.999 && DensityRank > DecorDensity`; при `dist > far` — состояние 2; иначе при `dist > OcclusionMinDistance && dist < 130` — `Physics.Linecast(focus, Center, 1 << Layers.Terrain)` (перекрытие ближе `d - 3` → состояние 3); иначе `dist > mid ? 1 : 0`. `ApplyDecorState` меняет только `Renderer.enabled` (state 1 — отключает детальные рендереры). Статистика: `DecorVisible/Simplified/Culled/Occluded`, `FloraVisible/Total`, `DecorWithColliders` (пересчитывается после кадра регистрации, когда временные коллайдеры примитивов уничтожены), `ReplacedMeshColliders`.
- `Update`: fallback-проверка `EnvironmentQuality.Tier != _lastTier`, пересчёт декора по таймеру `OcclusionInterval` или сдвигу фокуса > 4 м, `UpdateStormFx`. `FocusPoint()` — глаза игрока (`Player.transform.position + up*1.6`).
- `EnsureStormFx` / `UpdateStormFx`: `ParticleSystem` `StormDust` (loop, world space, box 46×16×46, ветер, процедурная круглая текстура 32×32, URP Particles/Unlit или Sprites/Default, без теней); `emission.rateOverTime = StormIntensity * StormParticleRate`; `renderer.enabled` при rate > 0.5; позиция следует за фокусом; туман `RenderSettings.fog` только при `StormIntensity > 0.02`: Low — `FogMode.Linear` (start 22, end 130→70), Medium/High/Ultra — `ExponentialSquared` с `StormFogDensity * intensity`.
- `EnsurePostFx`: рефлексия по типам `UnityEngine.Rendering.Volume`, `VolumeProfile`, `UnityEngine.Rendering.Universal.Bloom`, `Vignette`; `profile.Add<Bloom>(true)` возвращает компонент, `SetVolumeParam` пишет в `VolumeParameter<float>.value`; создаётся `QualityPostFx` (isGlobal = true, priority 50, sharedProfile) и включается на High/Ultra. Ошибки перехватываются, `PostFxAvailable = false`.
- Статистика/свойства: `CurrentTier`, `CurrentProfile`, `DecorTotal`, `DecorVisible`, `DecorSimplified`, `DecorCulled`, `DecorOccluded`, `DecorWithColliders`, `ReplacedMeshColliders`, `FloraTotal`, `FloraVisible`, `TotalLights`, `ActiveLights`, `StormRateNow`, `StormMaxParticles`, `FogActive`, `FogModeNow`, `FogDensityNow`, `PostFxAvailable`, `PostFxActive`.

### `GameSettings` / `SettingsPanel`
- `public static event Action<int> OnQualityChanged`; `ApplyQuality()`: `EnvQualityProfile q = EnvironmentQuality.Get(QualityIndex)`; `QualitySettings.lodBias`, `shadows`, `shadowDistance`, `shadowCascades`, `shadowResolution`, `pixelLightCount`, `antiAliasing`, `anisotropicFiltering`, `realtimeReflectionProbes`; URP-ассет через `SetUrpProp` (свойство или поле через рефлексию): `renderScale` 0.7/0.85/1.0/1.2, `shadowDistance`, `shadowCascadeCount`, `mainLightShadowmapResolution` 512/1024/2048/4096, `supportsHDR` (High/Ultra), `msaaSampleCount` 1/1/2/4; затем `OnQualityChanged?.Invoke(QualityIndex)`.

### `PlanetTerrain`
- `Lod0Radius = 128f` — константа; `_lod1Radius`, `_activeRadius`, `_lod1Res`, `_lod2Res`, `_lod1Shadows` — поля, настраиваемые `SetQuality(q)` (изначально 320/640/16/8 — как раньше на «Высоком»). `LodForDistance` — инстансный. `Refresh` использует `_activeRadius`; `BuildChunk` берёт разрешение из `_lod1Res/_lod2Res`, ставит `go.isStatic = true`, тени: LOD0 On, LOD1 On только на Ultra, LOD2 Off. `SetQuality`: при изменении удаляет только чанки `Lod >= 1`, чистит очередь/desired и вызывает `Refresh(_lastFocus)`; LOD0-чанки и их `MeshCollider` не пересоздаются. Свойства `ActiveRadiusNow`, `Lod1RadiusNow`, `Lod1ResNow`, `Lod2ResNow`.

### `WorldBootstrap` / `RuntimeKit`
- `Quality` (WorldQualityManager), `GeneratedRoot`; в `Start` после `Crafting.Initialize` — создание и инициализация менеджера; в конце `BuildExpedition` — `Quality.OnWorldRebuilt(_worldRoot)`; добавлен вызов `BuildAlienFlora()`.
- `AddDecorTag`, `AddDecorLight`, `AddSolidBox/Sphere/Capsule`; теги и примитивные коллайдеры расставлены в `BuildStartSiteAndFootprints` (`ApolloSite` — капсула, `RoverFrame` — коробка), `BuildCheckpoints` (`CheckpointLight`), `BuildRoadsideBeacons` (тег крупного декора, дистанция ×0.8, без коллайдера), `BuildSatelliteAndCapsule` (коробка), `BuildSceneryProps` (камни — сферы `scale*0.62`), `BuildFantasyProps` (кристальные поля — сфера r=2.3 + `CrystalLight`/`CrystalLightMinor`; шпили — `SpireTop` + капсула; монолиты — `RuneBack`/`Cap` + коробка).
- `BuildAlienFlora`: 66 кустов (s от 26 м шагом 26 м, |lat| 5,8–13,5 м, обход чекпоинтов), в каждом 6 примитивов без коллайдеров (`StalkA/B`, `LeafA/B`, `BulbA/B`, emission-фонарики трёх цветов), `DecorTag` Kind=0, `DensityRank = ((fi*37)%100)/100`.
- `RuntimeKit.ReplaceMeshCollidersWithPrimitives(root)`: для каждого `MeshCollider` берёт локальные габариты меша, удаляет его и добавляет `SphereCollider`/`CapsuleCollider`/`BoxCollider` по имени/форме; возвращает число замен. `RuntimeKit.MarkStaticTree(root)` — `isStatic = true` всему поддереву.
- Тест: `GraphicsQuality_EnvironmentLod_Culling_Colliders_And_StormFx` (+ `CollidersFingerprint`, `AssertGameplayIntact`); всего **10/10**.


---

## 27. v0.13.0 — SFX, FootstepSystem, StormAudio и MainAudioMixer

### Редакторный `AudioMixerSetup` (`Assets/Editor/AudioMixerSetup.cs`)
- `EnsureMixer()`: создаёт `Assets/Resources/Audio/MainAudioMixer.mixer` через рефлексию по внутренним типам `UnityEditor.Audio.AudioMixerController` / `AudioMixerGroupController` / `ExposedAudioParameter`: `CreateMixerControllerAtPath`, `CreateNewGroup`, `AddChildToParent`, `SetValueForVolume` (0 дБ), `exposedParameters` = массив `{ MasterVolume, SFXVolume, MusicVolume, VoiceChatVolume }` с GUID громкостей групп. `IsMixerReady` проверяет `FindMatchingGroups` для `Master/SFX/Music/VoiceChat` и `GetFloat` по открытым параметрам (в редакторе `SetFloat` может возвращать false, поэтому используется `GetFloat`). Вызывается в `SetupAndTest`, `CreateSceneMenu`, `BuildWindows`.

### `AudioManager` (static)
- `MixerResourcePath = "Audio/MainAudioMixer"`; `EnsureInitialized()` грузит микшер из Resources и находит группы `MasterGroup`, `SfxGroup`, `MusicGroup`, `VoiceChatGroup` (по точному имени через `FindMatchingGroups`).
- `LinearToDecibels(v)`: `v <= 0.0001 → -80 дБ`, иначе `Mathf.Clamp(Mathf.Log10(Mathf.Clamp(v, 0.0001f, 1f)) * 20f, -80f, 0f)`.
- `ApplyVolumes()`: пишет `MasterDecibels/SfxDecibels/MusicDecibels/VoiceChatDecibels` в `Mixer.SetFloat("MasterVolume"/"SFXVolume"/"MusicVolume"/"VoiceChatVolume")`, ставит `AudioListener.volume = 1f` (мастер-громкость через группу Master); без микшера — fallback `AudioListener.volume = MasterVolume`.
- `Route(AudioSource, AudioChannel)` — назначение группы SFX/Music/VoiceChat; `SfxOutput/MusicOutput/VoiceChatOutput`.
- API войс-чата: `VoiceChatOutput`, `ApplyVoiceChatSource(source)` (ставит `outputAudioMixerGroup = VoiceChatGroup`), `SetVoiceChatVolume(linear01)` (обновляет `GameSettings.VoiceVolume` и параметр `VoiceChatVolume` в дБ), `VoiceChatDecibels`, `VoiceChatVolumeLinear`.

### `Sfx` / `SfxSynth` (`Assets/Scripts/LunarVan/SfxSynth.cs`)
- `SfxId`: `UiOpen, UiClose, UiClick, CraftOpen, CraftClose, FootstepRegolith, FootstepMetal, FootstepVan, EngineLoop, SuspensionLoop, StairsServo, Shutter, StormWarningWind, StormRoar, StormDust, StormSand`. `SurfaceType { Regolith, Metal, VanInterior }`.
- Синтез 22 050 Гц моно через `Build(name, seconds, Func<float,float> sample, loop)`: для петель — кроссфейд хвоста 0.5 с в начало; для одноразовых — микро-фейды 5 мс. Клипы: UI (пневмо-клик + низкий сервопривод, мягкий щелчок), шаги (4 вариации на поверхность: реголит — хруст+галёжка; металл — партиалы 430–2480 Гц + щелчок; кабина — низкий глухой удар), двигатель (петля 2.4 с, 24/48/96/144 Гц), подвеска (петля 2 с), трап (мотор 185→310→220 Гц + пневматика + стоп), шторка (скольжение + лязг 690/1320/2050 Гц), 4 слоя бури (ветер-предупреждение, рёв, свист пыли, скрежет песка).
- `Sfx.PlayUi(id, volume, pitch)` — глобальный 2D-источник `GlobalSfx` (`DontDestroyOnLoad`, `spatialBlend=0`, группа SFX), `PlayOneShot`, счётчики `UiPlayCount`, `LastUiId`. `Sfx.PlaySpatial(id, pos, volume, pitch, minDist, maxDist, parent, pitchJitter)` — одноразовый 3D `AudioSource` (spatialBlend=1, логарифмический rolloff, группа SFX) + `SfxAutoDestroy` по длине клипа; счётчики `SpatialPlayCount`, `LastSpatialId`. `GetFootsteps(surface)`, `RandomFootstep(surface, out variant)`, `GetOne(id)`. `UiAudioSource` — публичный доступ к UI-источнику.

### `FootstepSystem` (компонент на игроке, создаётся в `PlayerRig.Create`)
- `Initialize(player)`: дочерний `FootstepAudio` c `AudioSource` (2D, `spatialBlend=0`, группа SFX), `AudioLowPassFilter` (выкл, 22 000 Гц) и `AudioReverbFilter` (выкл, Room, dry −2 дБ, room −1400, decay 0.45 с, reverb −8 дБ).
- `Update`: считает реальное горизонтальное перемещение `pos - _lastPos`; телепорт (> 2.2 м), смена режима, прыжок (`!IsGrounded`), Driving, пауза и респаун сбрасывают/не копят шаг. Длина шага: пешком 1.5 м, бег (скорость > 4.5 м/с) 1.9 м, в салоне 1.05 м. При пересечении порога — `DoStep(DetectSurface(), mode, sprint)`.
- `DetectSurface()`: `Physics.RaycastAll(origin = feet + up*0.35, down, 1.4, Van|Step|Terrain|Prop, QueryTriggerInteraction.Collide)`, сортировка по дистанции: слой `Step` → `Metal`; слой `Van` с именем `VanInteriorTrigger` (или режим InVan/Driving) → `VanInterior`; `Prop` с именем Metal/Bridge/Pad/Stairs/Landing → `Metal`; `Terrain` с таким именем → `Metal`, иначе `Regolith`.
- `DoStep`: случайная вариация, `pitch = Random.Range(0.92f, 1.08f)`, `volume = base (кабина 0.42 / металл 0.62 / реголит 0.52) × Random.Range(0.9,1) × (sprint ? 1.12 : 1)`; для `VanInterior` включает LowPass (1500 Гц) и реверберацию Room, для остальных выключает. Счётчики `StepCount`, `LastSurface`, `LastStepPitch`, `LastStepVolume`, `LocalLowPassActive`, `LocalReverbActive`.
- Мультиплеер: `static PlayRemoteFootstep(Transform remotePlayerModel, SurfaceType, bool sprint)` и `PlayRemoteFootstep(Vector3 pos, SurfaceType, bool sprint)` — создают одноразовый `RemoteFootstep` в точке модели удалённого игрока: `spatialBlend = 1.0`, логарифмический rolloff (min 1.4 / max 28 м), spread 30, doppler 0, группа SFX, pitch 0.92–1.08; для `VanInterior` добавляется LowPass 1500 Гц; автоудаление через `SfxAutoDestroy`. Локальные шаги (2D) не реплицируются.

### `StormAudio` (компонент на `WorldBootstrap`, создаётся в `Start` после `Quality`)
- `Initialize(world)`: 4 дочерних 2D-источника (loop, `spatialBlend=0`, группа SFX) с клипами `StormWarningWind/Roar/Dust/Sand`, у каждого `AudioLowPassFilter` (выкл, 22 000 Гц, Q 1.1); все играют с громкостью 0.
- `Update`: `inVan = Mode InVan/Driving`, `sealedCabin = inVan && Van.OpenWindowCount == 0 && Van.SideDoorClosed`; `Isolation01 = MoveTowards(..., sealedCabin ? 1 : 0, dt / 1.1f)`; `cabinMult = Lerp(1, 0.30, SmoothStep(0,1,Isolation01))`. Громкости: ветер `0.55 × WarningGain` (`warning ? Lerp(0.12,1, 1 - until/45) : active ? 0.35×intensity : 0`), рёв `0.62 × intensity`, свист `0.22 × intensity × (0.7+0.3·|sin(t·0.9)|)`, песок `0.34 × intensity × Lerp(0.3,1,nearVan)` (nearVan по дистанции до фургона), все × `cabinMult`. LowPass включается при `Isolation01 > 0.02 && (active || intensity > 0.01 || warning)`, `cutoff = Lerp(22000, 620, SmoothStep(0,1,Isolation01))`. Публично: `Isolation01`, `IsCabinSealed`, `IsCabinIsolated`, `WarningGain/RoarGain/DustGain/SandGain`, `EffectiveCutoffHz`, `LowPassEnabled`, `TotalVolumeNow`, `WindSource/RoarSource/DustSource/SandSource/Sources/Filters`.

### Изменения существующих файлов
- `GameSettings.ApplyAudioAndControls()` → `AudioManager.ApplyVolumes()`; `PlayerPrefs` уже хранит `lv_vol_*` (`Load/Save`).
- `SettingsPanel.BuildAudio`: все четыре ползунка вызывают `GameSettings.ApplyAudioAndControls()` и `Save()`; обновлён поясняющий текст.
- `GameUI`: `SetInventoryOpen` (звук `UiOpen/UiClose` только при реальной смене состояния), `OnMainSlotClicked`, `OnQuickSlotClicked`, `OnMainSlotRightClicked`, `OnEquipSlotClicked`, `OnUseButtonClicked` → `Sfx.PlayUi(SfxId.UiClick)`.
- `CraftingSystem`: `_audio` → группа SFX, громкость 1; `Open/Close` → `CraftOpen/CraftClose`; `StartCraftSelected` → щелчок. `CraftingPanel`: клик по карточке → `UiClick`.
- `PlayerRig`: `Footsteps` (компонент + инициализация), `IsGrounded`; `_sfx` → группа SFX, убрано двойное умножение на `SfxVolume`.
- `VanRig`: `RadioSource` → группа Music, убрано умножение на `MusicVolume`; `BuildVehicleAudio` (`EngineAudio`, `SuspensionAudio`, `StairsAudio` 3D в SFX), `UpdateVehicleAudio` (громкость/тон от газа/скорости/руля; запуск `StairsServo` при начале движения ступеней), `BuildInteriorTrigger` (`VanInteriorTrigger` — триггер-коробка 2.3×0.08×5.4 на y=1.0, слой Van).
- `ArmorWindow`: `Toggle/SetOpen` → `Sfx.PlaySpatial(SfxId.Shutter, ...)`.
- `WorldBootstrap`: `Storm` (StormAudio) и инициализация; `AddMetalPlatformTrigger` на стартовой (15 м) и финишной (20 м) площадках — триггеры Layer.Step для металлических шагов.
- Тест: `Audio_Mixer_UI_Footsteps_StormIsolation`; всего **11/11**.


---

## 28. v0.14.0 — карта 8 км, 4 биома, боковые лут-зоны, мосты и оптимизация

### `PlanetTerrain` (расширения)
- `BiomeType { CrystalForest, IndustrialCanyon, RiftBridges, GeyserPlateau }`, `SectionLength = 1000f`, `SectionBiomes = { Forest, Canyon, Rift, Geyser, Forest, Canyon, Rift, Geyser }` (8 секций = 8000 м), `BiomeBlendHalfWidth = 90f`; `SectionIndexAt(s)`, `BiomeTypeAt(s)`, `BiomeTintAt(s)`, `BiomeAccentAt(s)`, `BlendBiomeColor(s, byType)` — плавное смешивание цветов реголита/акцентов на границах секций (SmoothStep ±90 м). `BiomeTintByType` / `BiomeAccentByType` — палитры 4 биомов.
- `RouteLength = 8000f` по умолчанию; профиль `ProfileS/ProfileY` расширен до 30 опорных точек; `BuildRoutePath` — серпантины/подъёмы во всех 8 секциях; `RouteActualLength = 8000 м` (шаг 4 м, 2001 точек).
- Рельеф: `GenerateTerrainFeatures` — 14 плато, 5 продольных каньонов, поперечный каньон на s≈890, 4 глубоких разлома под мостами (`BridgeCenters = {2320, 2720, 6320, 6720}`, `BridgeHalf = 26`, `BridgeCount`, `IsBridgeAt(s)`, `NearBridgeCenter(s, margin)`) и 11 гребней. `GenerateCraters` — 28 героев + 58 случайных = 86 кратеров. Старые проверки s=560 (каньон справа +27 м, гребень слева −34 м) сохранены.
- `SidePois` (`SidePoi { S, Lateral, Kind, XZ, Pos, Radius }`): `GenerateSidePois` создаёт 14 площадок в 72–122 м от колеи (типы 0..3), `SurfaceHeight` мягко выравнивает их основание (радиус 14 м, плавный съезд до 1,45R). `SidePoiKindName`.
- `BuildBridges(Transform parent)` (вызывается из конструктора после `ComputeRouteHeights`): контейнер `Bridges`, сегменты `Bridge_{b+1}_Seg{k}` (6 сегментов на мост), `BoxCollider` настила (7,4 × 0,5 × len+0,25) на слое `Terrain`, верх коллайдера = y=0 (настил на 0,19 м выше `RouteWorldAt`), фермы/перила/аварийные огни (визуал, `Layers.Prop`), `isStatic = true`. Внутри `IsBridgeAt` `SurfaceHeight` не выравнивает полку под дорогу — под пролётом остаётся разлом (глубина ~40–47 м).
- **Альфамапа колеи (аналог `TerrainData.SetAlphamaps`):** `RoadDustCore = 2.6f`, `RoadDustFade = 8.5f`, разрешения `Lod0TexRes = 96`, `Lod1TexRes = 48`, `Lod2TexRes = 24`; `BuildChunkAlbedo(baseX, baseZ, res)` считает мировой цвет текселя: `RegolithColor(x,z,tint)` (шум + крупинки), `BiomeTintAt/BiomeAccentAt` у дороги или ленивый кэш `GetBiomeColors` (клетки 16 м, `NearestRouteFastEx` радиус 10 ячеек = 480 м), `SignedLateral` для рутсов, `BlendAlphamap(regolith, roadDust, accent, alpha)` (веса R/G/B/A, рутсы — затемнение 14%). Колея полузанесённая (`roadW = smooth * clamp(0.5 + patch*0.65) * 0.78`), без яркой ленты; на пролётах мостов не рисуется. Текстура кладётся в `MaterialPropertyBlock` (`_BaseMap`, `_MainTex`) рендерера чанка (материал общий, GPU Instancing сохраняется), хранится в `Chunk.Tex` и освобождается `DestroyChunk`. `BuildChunk`/`Refresh`/`SetQuality`/`Destroy` используют `DestroyChunk` (меш + текстура).

### `WorldBootstrap`
- `routeLength = 8000f`; в `BuildExpedition` порядок: `BuildRoadAndPads` (только площадки; `Road`/`RoadDash` удалены) → `BuildStartSiteAndFootprints` → `BuildCheckpoints` → `BuildRoadsideBeacons` → `BuildSatelliteAndCapsule` → `BuildPickups` → `BuildSidePois` → `BuildSceneryProps` → `BuildFantasyProps` → `BuildAlienFlora` → `BuildBiomeEnvironment`.
- `BuildCheckpoints`: 9 чекпоинтов (`fractions = 0, 0.125, …, 1`), старт/7 промежуточных на границах биомов/финиш; 9 писем (`П-01`…`П-09`, добавлены «Мост над разломом» и «Дымное плато»), `laterals` из 9 значений.
- `BuildRoadsideBeacons`: каждые 70 м, 4,2–5,6 м от оси, чередование сторон; каждый третий — аварийный маячок с `Lamp` + `PulseGlow` (тусклое мигание эмиссии через `MaterialPropertyBlock`), каждый шестой — `BeaconLight`; остальные — покосившиеся вешки с пыльным основанием. `DecorTag` (kind 1, scale 0.65), без коллайдеров.
- `WorldPickup.SideLoot`, `WorldPickup.PoiIndex`; `SpawnPickup(...)` возвращает `WorldPickup` и принимает `sideLoot = false, poiIndex = -1`.
- `BuildSidePois`: 14 зон `SidePoi_{i}_{KindName}` (ProbeWreck / DrillRig / CrystalGrotto / CargoContainers): корпус зонда с панелями и лампой, решётчатая буровая с лебёдкой/баком/трубами, грот с центральным кристаллом и 7 шардами + `CrystalLight`/`CrystalLightMinor`, стопка/упавший контейнер с рёбрами и створками. У каждой `DecorTag` (kind 1), `AddLodGroup`, примитивные `BoxCollider`/`SphereCollider` (на фрейме), `BeaconLight`, 4 предмета повышенного лута (`SideLoot = true`) на смещениях вокруг сооружения (кристаллы, электроника, металлолом, полимеры, лёд, доски).
- `BuildBiomeEnvironment`: `RiftMist_{b}_{k}` (20 эмиссивных пятен на дне разломов, `DecorTag` без коллайдеров), 7 лендмарков `Landmark_{GiantTree|TiltedTower|StoneArch}_{b}` (scale 1.5, `LODGroup`, примитивные коллайдеры, свет), затем циклы по `Planet.BiomeTypeAt(s)`:
  - лес: `ForestTree_{n}` (`BuildAlienTree`, изогнутые сегменты `Trunk*`, светящиеся `Canopy*`, `Detail*`), `GiantMushroom_{n}`, `AlienCoral_{n}` (kind 0);
  - каньон: `IndustrialOverpass_{n}`, `IndustrialPipes_{n}`, `IndustrialDerrick_{n}`, `IndustrialContainer_{n}`, `IndustrialBeacon_{n}` (пульсирующие лампы), всё с `LODGroup` (кроме мелких маяков) и коллайдерами;
  - разломы: `RiftCrystal_{n}` (`BuildCrystalCluster`) + `RiftPylon_{b}_{L/R}` у въездов на мосты (красный `PulseGlow`, `BeaconLight`);
  - гейзеры: `Geyser_{n}` (`BuildGeyser`: конус, светящееся жерло, `GeyserSteam` ParticleSystem с общим `GeyserSteamMaterial()`), `FloatingStone_{n}` (`BobRoot` + `FloatBob`, статичный `SphereCollider` на фрейме), `BigCrystal_{n}`.
- `AddLodGroup(root, height, params Renderer[] simplified)`: `LOD[]` из двух уровней (0.20 — все рендереры, 0.025 — упрощённый набор `Trunk/Deck/Pillar/...` или треть рендереров), `RecalculateBounds`, `size = max(bounds, height)`, `fadeMode = None`.
- `PulseGlow` (`Assets/Scripts/LunarVan/PulseGlow.cs`): синусоида в кубе, `MinIntensity..MaxIntensity`, пишет `_EmissionColor` в `MaterialPropertyBlock` (материалы не клонируются).
- `FloatBob` (`Assets/Scripts/LunarVan/FloatBob.cs`): покачивание/медленное вращение визуала (`BobRoot`), коллайдер на родительском статичном фрейме.
- `AddSolidBox/AddSolidSphere/AddSolidCapsule`, `AddDecorTag`, `AddDecorLight` — без изменений API; `RuntimeKit.Lit` теперь ставит `m.enableInstancing = true`.

### `EnvironmentQuality` / `WorldQualityManager`
- `GeyserSteam` список: при `OnWorldRebuilt` собираются `ParticleSystem` с именем `GeyserSteam`; `GeyserCount`; в `ApplyPreset` `rateOverTime = BaseRate × {0.35, 0.65, 1.0, 1.3}` и `maxParticles = {8, 14, 22}` для Low/Medium/High/Ultra. Коллайдеры, геймплейные объекты и частицы не меняют физику.
- Инвариант коллайдеров сохранён: `FloatBob` двигает только `BobRoot`, коллайдер `FloatingStone_*` статичен; менеджер по-прежнему меняет только `Renderer.enabled`, `Light.enabled`, `shadowCastingMode`, LOD рельефа LOD1/2, частицы/туман/Volume.

### Тесты
- `BigMap_...`: длина > 7500 м, протяжённость > 3000 м, пропуск пролётов мостов при проверке ровности полки, 9 чекпоинтов/почтоматов, базовые ресурсы ≤15 м (`!SideLoot`), боковой лут 50–150 м (`SideLoot`, `PoiIndex`).
- `Survival_...`: максимум удаления кристаллов считается только для кристаллов вдоль колеи (`!SideLoot`).
- `GraphicsQuality_...`: дополнительно `GeyserCount > 10`, плотность пара гейзеров ниже на Low и выше на Ultra, чем на High.
- Новый `WorldV014_Biomes_SidePois_Landmarks_Bridges_LodInstancing`: 8 секций/4 биома, плавные цвета на границе 1000 м, отсутствие `Road`/`RoadDash`, альфамапа LOD0-чанков, 4 моста (`BoxCollider`, слой Terrain, Static, глубина разлома > 7 м), 14 лут-зон (все 4 типа, 50–150 м, `DecorTag`, `LODGroup`, примитивные коллайдеры, 56 предметов `SideLoot`), 7 лендмарков и 9 освещённых чекпоинтов, наполнение биомов, `LODGroup >= 40`, 100% `enableInstancing` у геометрии декора, `Static`, 0 `MeshCollider` в декоре. Итого **12/12 PlayMode**.


---

## 29. v0.15.0 — LunarStormManager: буря каждые 20 минут, фазы, туман 3 м, холодная палитра и слои эффектов

### `LunarStormManager` (`Assets/Scripts/LunarVan/LunarStormManager.cs`)
- Инспектор: `public float stormIntervalSeconds = 1200f`, `public float stormPeakSeconds = 150f`, `public Key quickTestKey = Key.F9`; `[ContextMenu("Быстрый тест: запустить лунную бурю")] QuickTestStorm()`; в `Tick(dt)` обрабатывается `Keyboard.current[quickTestKey].wasPressedThisFrame`.
- Константы: `StormWarningLead = 50f` (45–60 с), `StormFadeSeconds = 10f`, `StormAmbientColor = (0.18, 0.24, 0.34)`, `StormSunColor = (0.62, 0.72, 0.85)`, `StormSunIntensityFactor = 0.28f` (с молнией до ~33%), `StormFogColorR/G/B = 0.14/0.19/0.27`, `StormFogDensityPeak = 0.58f`, `StormVisibilityMeters = 3f`.
- Расписание: `_expeditionTime` растёт в `Tick`; `ResetStorm()` ставит `_nextStormAt = max(60, stormIntervalSeconds)` (первый пик через 20 минут); конец пика ставит `_nextStormAt = _stormPeakStart + interval` (ровно каждые 20 минут от начала пика). `ForceStorm(seconds = 0)` — `seconds <= 0 → StormPeakSeconds`, минимум 1 с; `StormActive` — только пик; `StormIntensity` (радиация) `MoveTowards` к 1/0 со скоростью 2.5/3.5 с (как раньше); `StormVisual` (визуал) плавно идёт к 1 в пике (3.5 с), к `Lerp(0.06, 0.38, Approach01)` в приближении (5 с) и к 0 при стихании (`StormFadeSeconds = 10 с`); `StormWarning`, `StormPhase` (0/1/2), `SecondsUntilStorm`, `StormTimeLeft`, `Approach01`, `Gust01`, `WindStrength01`, `WindDirection`, `WindPushSpeed`, `CameraShakeAmplitude/Pos/Euler`, `LightningFlash/Count`.
- Молнии: раз в 3.2–8.5 с при `StormVisual > 0.55` и `EnvironmentQuality.Current.StormLightning` (High/Ultra); `TriggerLightning()` возвращает false на Low/Medium; `LightningFlash` затухает за ~0.3 с.
- Свет и палитра: `Tick` считает `sunColor = Lerp(base, StormSunColor, v)`, `sunIntensity = Lerp(base, base*0.28, v)*(1+flash*0.18)`, `ambient = Lerp(baseAmbient, (0.18,0.24,0.34), v) + flash*(0.08,0.11,0.15)` (не ноль), `fill = Lerp(baseFill, baseFill*0.35, v)`, `skyExposure = Lerp(base, base*0.38, v)+flash*0.25`; вызывает `WorldBootstrap.ApplyStormLighting(...)`; `ResetStorm → RestoreBaseLighting()`. `CurrentAmbient/CurrentSunColor/CurrentSunIntensity` — для тестов.
- Ветер: `WindStrengthFor(pos)` возвращает 0 в радиусе 5.5 м от броневика (аэродинамическая тень/трап), плавно растёт до 12 м; `WindPushSpeedFor = WindStrengthFor * 2.4` м/с.
- Сеть: `StormNetworkState` (`expeditionTime, nextStormAt, stormPeakStart, stormActive, stormTimeLeft, stormIntensity, stormVisual`), `CaptureNetworkState()`, `ApplyNetworkState(state)`, `SyncStormTimeFromHost(hostTime)` (сдвигает `_expeditionTime`, `_nextStormAt`, `_stormPeakStart`).
- `WorldBootstrap`: создаёт `StormManager` после `BuildSky()` и до `BuildExpedition()`; свойства `StormActive/StormIntensity/StormWarning/StormPhase/ExpeditionTime/SecondsUntilStorm/StormTimeLeft` делегируют менеджеру (`StormIntensity` имеет setter для тестов); `ForceStorm` и `ResetStorm` — обёртки; `UpdateStorm(dt)` вызывает `StormManager.Tick(dt)` и `UI.SetWeather(...)`. В `BuildSky` запоминаются `_baseSunColor/_baseSunIntensity/_baseFillIntensity/_baseAmbientColor/_baseSkyExposure`, `_fillLight`; `internal ApplyStormLighting` / `RestoreBaseLighting`.

### `EnvironmentQuality` — визуал бури
- `EnvQualityProfile`: `StormFogDensity = 0.58f` и `StormFogMode = 2` **у всех** пресетов; новые поля `StormCloudRate/Max`, `StormStreakRate/Max`, `StormHeadlightRate/Max`, `StormSparkRate/Max`, `StormLightning`; значения по Low/Medium/High/Ultra: облака 5/24, 11/70, 22/160, 30/230; струи 16/36, 42/100, 95/220, 130/310; фары 12/20, 28/55, 55/120, 75/170; искры 0/0, 5/36, 16/85, 24/120; молнии false/false/true/true. Старые `StormParticlesMax/Rate` для слоя `StormDust` сохранены (90/18, 280/55, 700/130, 1200/220).
- `EnsureStormFx`: текстура `EnsureStormParticleTexture` (48×48 мягкий круг); `CreateStormParticleMaterial(name, lit, tint, additive)` — `URP Particles/Lit` для взвеси и облаков (холодный сине-серый `_BaseColor`, лёгкий `_EmissionColor`, `enableInstancing`), `URP Particles/Unlit` аддитивный для струй/взвеси фар/искр; `CreateStormParticleObject` — цикл, World simulation, Box shape, emission 0, рендерер выключен.
- Слои: `StormDust` (0.06–0.22, 30×12×30, ветер 8–16 м/с), `StormClouds` (1.5–3.6, 2.4–4.4 с, 34×10×34, ветер 2.5–6.5, шум/градиент альфы), `StormStreaks` (Stretch, lengthScale 5.5, 18–34 м/с), `StormHeadlightDust` (позиция `van.position + up*1.75 + fwd*5.8`, Box 2.8×1.5×9.5), `StormHullSparks` (позиция `van.position + up*2`, Box 3.3×3.0×9.2, randomDirectionAmount 1).
- `UpdateStormFx`: `visual = StormManager.StormVisual`; эмиссии слоёв = `visual * rate * (0.8 + 0.4*gust)`, искры = `max(visual, Approach01*0.45) * sparkRate * (0.45 + 0.8*gust)`; `SetStormWind` обновляет velocity.x/z по `WindDirection`; позиции слоёв у `FocusPoint()`; фары `VanRig.Headlights` `intensity Lerp(2.6, 6.2, visual)`, `range Lerp(30, 44, visual)`; туман `fog = visual > 0.01`, `Exp2`, `fogColor = (0.14,0.19,0.27) + flash*(0.06,0.08,0.11)`, `fogDensity = profile.StormFogDensity * visual`; `StormVisibilityNow = sqrt(3)/fogDensity`; `UpdateStormLightning` — молния `StormLightning` (сегменты из `Sprites/Default` + Point Light 55 м) активна при `_profile.StormLightning && flash > 0.03`, переставляется вдалеке по `LightningCount`.
- Постобработка: `EnsurePostFx` добавляет `FilmGrain` (`_postGrain`) через рефлексию, если тип найден; `ApplyPreset` ставит базовые Bloom/Vignette/Grain; в `UpdateStormFx` при активном Volume: `bloom = profile.BloomIntensity + visual*0.42 + flash*0.25`, `vignette = profile.VignetteIntensity + visual*0.16 + rad*0.14`, `grain = visual*(0.22 + rad*0.55) + flash*0.12` (`rad = Player.Health.RadiationLevel`); публичные `PostBloomNow/PostVignetteNow/PostGrainNow`, `StormCloudRateNow/MaxParticles`, `StormStreak...`, `StormHeadlight...`, `StormSpark...`, `StormActiveLayers`, `StormLightningVisible`, `LightningSupported`, `StormVisibilityNow`, `FogColorNow`.
- `ApplyStormLayerLimits` применяет лимиты/шум слоёв (шум `_storm` только High/Ultra, шум облаков с Medium) и гасит молнию на Low/Medium.

### `VanRig` и `PlayerRig`
- `VanRig`: `Light[] _headlights` / `Headlights` — два Spot Light у фар (`HeadlightBeamL/R`, localPos (±1.0, 1.74, 4.52), `Euler(3,0,0)`, intensity 2.6, range 30, spotAngle 56/26, без теней). В `FixedUpdate` (только при активной физике/вождении) при `StormVisual > 0.05`: `AddForceAtPosition(wind * sv*(800 + 2200*gust), pos + up*2, ForceMode.Force)` и `AddTorque(fwd * sin(...) * 620 * sv * (0.4+0.6*gust), ForceMode.Force)` — лёгкий крен/покачивание подвески.
- `PlayerRig.UpdateOnFoot`: `windStr = StormManager.WindStrengthFor(pos)`; `targetVel = targetVel * Lerp(1, 0.60, windStr) + WindDirection * (windStr*2.4)`; без ввода игрок остаётся на месте только при `windStr < 0.02` (в бурю сносит); `UpdateCameraTransform` добавляет `CameraShakePos/Euler` к камере от первого лица; `UpdateDriving` каждый кадр ставит камере кабины базовые localPos/Rot + аттенюированную тряску (`*0.6`/`*0.65`).

### Тесты
- `Hud_...`: проверяет `LunarStormManager` (1200 с, пик 120–180 с, лид 45–60 с), фазу предупреждения за 40 с и вне лида; таймеры через `Field/SetField(sm, "_nextStormAt"/"_expeditionTime"/"_stormWarned")`.
- `GraphicsQuality_...`: на Low `FogMode.ExponentialSquared`, `StormVisibilityNow` 2.4–4.0 м; остальные проверки сохранены.
- `Audio_...`: таймеры через `LunarStormManager`; слои SFX/изоляция без изменений.
- Новый `StormV015_20MinCycle_Phases_3mFog_Palette_Fx_Wind_And_Quality`: 1200/150 с, первый пик >1100 с, спокойный ветер (снос <0.08 м), фаза приближения (fog on, плотность <0.30, визуал 0.08–0.55, искры >0, HUD mode 1, солнце ещё не на пике), пик (fogDensity 0.54–0.62, видимость 2.4–4.0 м, fogColor сине-серый не чёрный, ambient b>0.28/r>0.13, солнце 24–36% и холодное, фары >4.5, 5 слоёв, облака lit `Particles/Lit` и сине-серые, `TriggerLightning` + `StormLightningVisible`, тряска >0.12, ветер, Bloom/Vignette/Grain и `FilmGrain` в Volume, grain >0.30 при радиации), снос в бурю >0.25 м за 0.9 с, Low/Medium/Ultra (одинаковые плотность/видимость тумана, меньше частиц, молнии off/off/on, искры 0/>, пост off/off/on), сетевая синхронизация `CaptureNetworkState/ApplyNetworkState/SyncStormTimeFromHost`, `QuickTestStorm` (полный пик). Итого **13/13 PlayMode**.


---

## 30. v0.16.0 — компактный HUD и удаление лишней инструкции управления

### `GameUI.BuildHud`
- Удалены поле `_hint` и создание текстового блока `Hint` с инструкцией `WASD — идти · Shift — бег …` в правом верхнем углу. Поле объявления: `Text _objectiveTitle, _objectiveSub, _prompt, _status, _toast;`.
- `_oxygenPanel` (`VitalsPanel`): `RectTransform` 400×138 (было 620×214, −35,5% по обеим осям), `anchoredPosition = (22, 20)`. Все дочерние элементы пересчитаны под компактную сетку (координаты от левого нижнего угла панели):
  - `VitalsLine` (0,135,400×2), `VitalsAccent` (0,135,78×2), `VitalsCorner` (0,0,2×135);
  - `VitalsHeader` — 10 px, (10,119,380×14), текст «ЖИЗНЕОБЕСПЕЧЕНИЕ · ЭКСПЕДИЦИЯ»;
  - HP: `HpLabel` 14 px (10,94,30×22), `HpValue` 13 px (40,94,94×22), `HpBar` (138,100,190×9), `HpPercent` 12 px (334,94,56×22, MiddleRight);
  - O₂: `O2Icon` 22 px (8,61), `OxygenText` 10 px (36,72,354×15), `O2Bar` (36,62,354×8);
  - RAD: `RadLabel` 12 px (8,38,32×18), `RadBar` (42,43,206×8) с `RadCriticalMark` (2×14 на 25%), `RadText` 10 px (252,38,140×18, MiddleRight);
  - фильтр: `FilterRow` (8,17,384×20), `FilterIcon` 16 px (3,2), `FilterText` 10 px (22,2,214×16), `FilterBar` (240,7,136×6);
  - `Status` 10 px (10,1,380×14).
- `_weatherPanel` (`WeatherPanel`, 440×60) перенесён в правый верхний угол `(-22, -22)` (было `(-28, -112)` — освободившееся место от удалённой подсказки).
- Логика `SetHealth`, `SetOxygen`, `SetRadiation`, `SetWeather`, `SetStormStatus`, `UpdateHudAnimations`, `HealthSystem`, `PlayerSave`/`SaveSystem` не изменялась.
- Тест `Hud_...`: добавлены проверки `vitals.rect.width` в `[620×0.55, 620×0.70]`, `vitals.rect.height` в `[214×0.55, 214×0.70]`, минимальных размеров шрифтов (HP ≥12, O₂/RAD/фильтр ≥10), иконки O₂ ≥16 px, отсутствия текста «WASD — идти» во всех `Text` интерфейса и активности `WeatherPanel` в правом верхнем углу. Итого **13/13 PlayMode**.


---

## 31. v0.17.0 — расширенный салон, модули, приборка, VehiclePowerSystem, сбои и сетевой снимок

### `VanRig` (геометрия и планировка)
- `HalfWiden = 0.25f`, `DoorLandingX = 1.71f`; `_mounts` x ±1.33; визуал колёс `restLocal.x = side*1.87`, фендеры `cx = side*1.89`, рычаги подвески `1.65/1.67`; ширина пола 3.06, крыши 3.22, стены/окна ±1.58/±1.61, дверь x=1.595 (и в `Update`), порожек/ступени/направляющие сдвинуты на +0.25 от `DoorLandingX`, нос/корма/зеркала/крыша расширены на +0.5 (полный список — в коде BuildVisuals). `BuildPhysics`: 5 `BoxCollider` — left center −0.39 size 2.44, right front/rear/sill/header center x=1.22 size 0.78; `VanInteriorTrigger` size (2.8, 0.08, 5.4).
- Только два кресла: `BuildSeat(..., VanInteractKind kind)` создаёт `BoxCollider`-триггер и `VanInteriorInteractable`; `DriverSeat` (−0.68,1.28,2.05), `PassengerSeat` (0.85,1.28,2.05). Задние кресла и стол удалены; добавлена разметка рабочей зоны (`WorkspaceMat`).
- `BuildWorkbench` перенесён к левой стене: root (−1.30,0.95,−1.38), `localScale = (-1, 0.82, 1)` (зеркало к центру, верх <1.98 м). `BuildGenerator` — root (1.22,0.95,−1.35), поворот Y=90° (гнездо/экран в проход), `CrystalEnergyReceiver`, `_generatorRoot`, `GeneratorLocalAnchor`, `_generatorCore/_generatorLight`; `BuildFusePanel` — root (1.485,1.62,−2.35) на правой стене, `FuseDiagnosticsPanel`; `BuildDashboard` — `_dashboardRoot` (−0.18,2.065,2.755), `PanelPlate`, `HermeticPanel/HermeticLed/HermeticBarA/B`, `GeigerDial/GeigerFace/GeigerTick/GeigerNeedle/NeedleBlade`, `ChargeBack/ChargeSeg0..4`, тумблеры `ToggleHeadlights/ToggleInteriorLights` (рычажок, LED, триггер), `PassengerDisplay` (1.26,2.07,2.745); `BuildInteriorLights` — 3 `Light` под потолком; `_cabinGlowMat`/`_ceilingStrips` для потолочных полос.
- `MakeInteractable(...)` добавляет `BoxCollider` (isTrigger) + `VanInteriorInteractable` на слой `Layers.Interactable`; в конце `BuildVisuals` слои интерактивных точек восстанавливаются после `SetLayer(Van)`.
- `BuildVehicleSystems()`: создаёт `VehiclePowerSystem`, подписывает `OnQuirkStarted/OnQuirkCleared/OnCrystalCharged`, вызывает `UpdateVehicleSystems(0)`. `Update()` вызывает `UpdateVehicleSystems(dt)`.
- `UpdateVehicleSystems(dt)`: `Power.Tick(dt, stormActive, stormVisual)`; мерцание `_cabinFlicker` при `InteriorFlicker`; лампы/полосы по `InteriorFactor * _cabinFlicker`; фары `Lerp(2.6,6.2,stormVisual) * HeadlightFactor * _headlightFlicker`, вкл/выкл по порогу; рычажки/LED тумблеров; гермозамок (`CabinHermetic` → `_hermeticOnMat` + PulseGlow ровный; иначе `_hermeticOffMat`, частое мигание, `_hermeticAlarmTimer` каждые 1.6 с → `Sfx.PlaySpatial(HermeticBeep)`); детектор (`_geigerLevel = max(0.025, approach*0.5, stormVisual*0.7, RadiationRaw)`, `_geigerAngle = Lerp(62,-62,level)`, треск `GeigerTick` по таймеру); заряд (5 сегментов + пассажирский LED); генератор (`GeneratorGlow`, `GenCoreOn/Off`, масштаб/свет); `_fuseLed` (`DashFuseOk/Bad`).
- Публичные методы/свойства: `ToggleHeadlights()`, `ToggleInteriorLights()`, `TryChargeFromCrystal(Inventory, out float added)`, `ResetElectronics()`, `NotifyHardImpact(float)`, `OnCollisionEnter`; `CaptureVehicleNetworkState()/ApplyVehicleNetworkState(VehicleNetworkState { PowerNetworkState power; bool[] windowsOpen; })`; свойства `Power`, `DashboardRoot`, `GeneratorTransform`, `FusePanelTransform`, `InteriorInteractables`, `ToggleHeadlightsInteractable`, `ToggleInteriorInteractable`, `GeneratorInteractable`, `FusePanelInteractable`, `HermeticLed`, `GeneratorCoreRenderer`, `FuseLed`, `InteriorLights`, `HeadlightsOn`, `InteriorLightsOn`, `CabinHermetic`, `CabinPowerLeak`, `GeneratorGlow`, `GeigerLevel/NeedleAngle`.

### `VehiclePowerSystem.cs`
- Инспектор: `chargePercent=100`, `headlightsDrainPerSecond=0.12`, `interiorLightsDrainPerSecond=0.05`, `sealingDrainPerSecond=0.25`, `crystalChargePercent=35`, `lowPowerThreshold=15`, `quirkChanceOnImpact=0.35`, `quirkChanceOnStorm=0.25`, `impactThreshold=4`, `quirkDurationSeconds=8`, `resetImmunitySeconds=20`.
- `Tick(dt, stormActive, stormVisual)`: `SealingActive = stormLoad > 0.05 && HasPower`; расход = фары + свет + герметизация*stormLoad; таймер сбоя; один бросок шанса сбоя на пик бури. `PowerFactor = clamp(charge/low)`, `HeadlightFactor = HeadlightsOn ? PowerFactor * (HeadlightDrop ? 0.32 : 1) : 0`, `InteriorFactor`, `CabinProtectionLeak = clamp01(1 - charge/low) * 0.45`.
- Сбои: `VehicleQuirk { None, InteriorFlicker, ShutterOpen, HeadlightDrop }`; `TryTriggerQuirk/ForceQuirk/ClearQuirk/ResetQuirks`, события `OnQuirkStarted/OnQuirkCleared/OnCrystalCharged/OnQuirkRefreshed`; звук `QuirkZap` (SFX). `TryChargeFromCrystal(inv, out added)` проверяет `inv.Count("crystal")`/`inv.Remove("crystal",1)`, добавляет 35%, `GeneratorGlow=1`, звук `GeneratorCharge` (SFX).
- `PowerNetworkState` (`chargePercent, headlightsOn, interiorLightsOn, activeQuirk, quirkTimeLeft, generatorGlow`) + `CaptureState()/ApplyState(...)`.

### `VanInteriorInteractable.cs`
- `VanInteractKind { DriverSeat, PassengerSeat, Generator, FusePanel, ToggleHeadlights, ToggleInteriorLights }`; поля `Van, Kind, AimLocalOffset, Lever, LeverOnEuler, LeverOffEuler, Led, LedOnMat, LedOffMat`; `AimPoint`; `RefreshVisual(bool on)`.

### `PlayerRig`
- `VanHalfWidth = 1.43`; вход снаружи `vlp.x < 1.60`; `EnterVan` clamp x ≤1.12; `ExitVan` в `DoorLandingX`; загрузка clamp x ≤1.37. В `UpdateInVan`: запрет входа в габариты верстака (`z −2.15…−0.60, x < −0.92`) и генератора/щитка (`z −2.80…−0.82, x > 0.90`); состояние `_passengerSeated` (E у кресла пассажира садит/поднимает, глаза ниже на 0.26); `FindAimedVanInteractable()` (Raycast 3.4 м по `1<<Layers.Interactable`, `Collide`); `HandleVanInteractable(...)`: кресла, тумблеры, генератор (подсказки по заряду/кристаллу), щиток (ремкомплект — мгновенно; иначе удержание E `FuseHoldSeconds=1.2`).
- `IsOnFoot` ветка входа: `vlp.x > 0.45 && vlp.x < 1.60`; `SpawnAt`/`EnterDriving`/`ExitVan` сбрасывают `_passengerSeated`.

### `HealthSystem`, `SfxSynth`, сохранение
- `HealthSystem`: `radInside = clamp01(stormIntensity * (van.WindowRadiationFraction + van.CabinPowerLeak))`; при 100% заряде `CabinPowerLeak=0` (поведение не изменилось), при 0% — 0.45; логика кислорода/фильтра/безопасной зоны/респауна не тронута.
- `SfxSynth`: новые `SfxId.ToggleClick, HermeticBeep, GeigerTick, GeneratorCharge, FuseReset, QuirkZap` + процедурные генераторы; все клипы доступны через `Sfx.GetOne` и играются `Sfx.PlaySpatial` в группе SFX.
- `SaveSystem.VanSave`: `batteryCharge, headlightsOn, interiorLightsOn, powerQuirk, powerQuirkTimeLeft, windowsOpen`; `SaveData.version=2`; `WorldBootstrap.CreateSaveData` — `Van.CaptureVehicleNetworkState()`, `ApplySaveData` — `Van.ApplyVehicleNetworkState(...)` (для version <2 — заряд 100, тумблеры включены, шторки не перезаписываются).
- `EnvironmentQuality.UpdateStormFx`: больше не перезаписывает яркость/дальность фар (управляет `VanRig.UpdateVehicleSystems` с учётом энергосистемы/сбоев).
- Тесты: `VanV017_WidenedBody_Modules_Dashboard_Power_Quirks_And_Network` (см. README 3.15); всего **14/14 PlayMode**.


---

## 32. v0.18.0 — реальные CC0-аудиофайлы вместо процедурного синтеза

### Аудиоассеты (`Assets/Audio/...`)
- `UI/`: `ui_open.ogg`, `ui_close.ogg`, `ui_click.ogg`, `craft_open.ogg`, `craft_close.ogg`, `craft_assembly.ogg`.
- `Footsteps/`: `regolith_0..3.ogg` (Kenney Impact `footstep_concrete`), `metal_0..3.ogg` (Kenney Impact `impactMetal_light`), `van_0..3.ogg` (Kenney Impact `footstep_carpet`).
- `Vehicle/`: `toggle_click.ogg` (Interface `switch_002`), `generator_charge.ogg` (Sci-Fi `forceField_001`), `hermetic_beep.ogg` (Interface `error_004`), `geiger_tick.ogg` (Interface `tick_001`), `fuse_reset.ogg` (Digital `powerUp3`), `quirk_zap.ogg` (Digital `zap1`), `engine_loop.ogg` (Sci-Fi `spaceEngineLow_000`), `suspension_loop.ogg` (Sci-Fi `engineCircular_000`), `stairs_servo.ogg` (Sci-Fi `doorOpen_001`), `shutter.ogg` (Impact `impactMetal_medium_000`), `suffocation.ogg` (RPG `cloth1`), `radiation_tick.ogg` (Interface `toggle_001`).
- `Storm/`: `storm_wind.wav` (OGA `wind1.wav`, qubodup, CC0), `storm_roar.wav` (OGA `wind2.wav`, qubodup, CC0), `storm_dust.ogg` (OGA `wind-whoosh-loop`, CC0), `storm_sand.wav` (OGA `wind3.wav`, CC0).
- `Music/`: `radio_tishina.ogg` (OGA `ObservingTheStar.ogg`, StumpyStrust, CC0), `radio_wave666.ogg` (OGA `dark_cavern_ambient_001.ogg`, CC0).
- `Licenses/` — `License.txt` паков Kenney; `LICENSES.md` — таблица источников/авторов/CC0.

### `AudioLibrary.cs` + `AudioAssetSetup.cs`
- `SfxClipEntry { SfxId id; AudioClip clip; }`; `AudioLibrary : ScriptableObject` с полями `sfx[]`, `footstepsRegolith[4]`, `footstepsMetal[4]`, `footstepsVan[4]`, `radioTishina`, `radioWave666`, `suffocation`, `radiationTick`, методами `Get(SfxId)`, `GetFootsteps(SurfaceType)`.
- `AudioAssetSetup.EnsureLibrary()` (`[MenuItem("Lunar Van/Аудио — перепривязать CC0 клипы")]`): `AssetDatabase.Refresh()`, `ConfigureLongClip` для `storm_wind.wav`, `storm_roar.wav`, `storm_sand.wav` (AudioImporter → CompressedInMemory/Vorbis/quality 0.6), создаёт/обновляет `Assets/Resources/Audio/AudioLibrary.asset`, заполняет все 23 записи SFX, 12 шагов, 2 радио, `suffocation`, `radiationTick`; логирует `AudioLibrary готова: sfx=23, footsteps=12, radio=2, missing=0`. Вызывается в `PrototypeSetup.CreateSceneMenu/SetupAndTest/BuildWindows`.

### Очистка C#
- `SfxSynth.cs`: удалены все `Build*`, `White`, `Build`, `AudioClip.Create`; `SfxId` дополнен `CraftAssembly`; `Sfx.Library` лениво грузит `Resources.Load<AudioLibrary>("Audio/AudioLibrary")`; `GetOne`/`GetFootsteps`/`RandomFootstep`/`GetRadioClip`/`GetSuffocation`/`GetRadiationTick` берут реальные клипы (кэш `Dictionary<SfxId, AudioClip>`); `PlayUi`, `PlaySpatial` (SFX-группа, 3D) и `SfxAutoDestroy` сохранены; при отсутствии клипа — warning и безопасный пропуск.
- `RadioSynth.cs` удалён; `VanRig.BuildRadio` берёт `Sfx.GetRadioClip(0/1)`.
- `CraftingSystem`: `_craftClip = Sfx.GetOne(SfxId.CraftAssembly)`; `BuildCraftClip` удалён.
- `PlayerRig`: `_suffClip = Sfx.GetSuffocation()`, `_radClip = Sfx.GetRadiationTick()`; `BuildSuffocationClip`/`BuildRadiationClip` удалены.
- `FootstepSystem`: guard `if (clip == null) return;` в `DoStep` и `PlayRemoteFootstep`; комментарии обновлены.
- `StormAudio`: `s.clip = Sfx.GetOne(id)` (реальные CC0-клипы из `Assets/Audio/Storm`).
- Привязка групп микшера не изменилась: `AudioManager.Route` → SFX/Music/VoiceChat; громкости в `Sfx.Play*`/`StormAudio`/`FootstepSystem`/`VanRig` подобраны умеренно.

### Тесты
- `Audio_Mixer_UI_Footsteps_StormIsolation`: добавлен блок 1б — `Sfx.Library != null`, каждый `SfxId` имеет непустой клип, 12 шагов >0.05 с, радио >10 с, удушье/радиация, двигатель >1 с, ветер бури >5 с.
- Тесты с `ForceStorm` (ArmoredWindows, Survival, Hud, GraphicsQuality, Audio) отключают `Power.quirkChanceOnStorm/OnImpact` для детерминированности; `VanV017` проверяет сбои принудительно.
- Итого **14/14 PlayMode**; `SetupAndTest` OK; Windows x64 — сборка успешна.


---

## 33. v0.19.0 — автосохранение 15 минут, «Бортовой инструктаж», контекстные подсказки и тултипы

### `AutoSaveManager.cs`
- `DefaultAutoSaveIntervalSeconds = 900f` (15 минут реального времени), `autoSaveIntervalSeconds`, `indicatorSeconds = 2.6f`, `autoSaveEnabled`.
- `Initialize(WorldBootstrap)`, `SetHostAuthority(bool)` (в мультиплеере пишет только хост/сервер), `ResetTimer()`, `Tick(float deltaSeconds)` (unscaled-время в `Update`, пропуск во время `IsLaunching`), `SaveNow(string reason = "manual", bool showIndicator = true)`.
- `SaveNow` → `_world.CreateSaveData()` → `SaveSystem.Save(data)` (атомарно в `Application.persistentDataPath/saves/slot1.json`), `data.saveReason`, `data.isAutoSave = reason == "timer" || reason == "checkpoint"`, счётчики `AutoSaveCount`, `CheckpointSaveCount`, `TotalSaveCount`, `BlockedNonHostSaves`, `FailedSaveCount`, `LastSavePath`, `LastSaveReason`, `LastSaveRealtime`.
- Индикатор: `GameUI.ShowAutoSaveIndicator("Автосохранение...", 2..3 с)` — панель в правом нижнем углу, `CanvasGroup` плавно затухает, без паузы/timeScale.
- Вызовы: `WorldBootstrap.ActivateCheckpoint` (не silent) → `AutoSave.SaveNow("checkpoint")`; `TutorialManager.CompleteTutorial` → `SaveNow("tutorial", false)`; таймер в `Update`.

### `SaveSystem.cs` (формат v3, обратно совместим с v1/v2)
- `PlayerSave`: добавлены `filterActive`, `radiation`.
- `VanSave`: добавлен `rotation` (Quaternion), сохранены `position/forward/batteryCharge/headlightsOn/interiorLightsOn/powerQuirk/powerQuirkTimeLeft/windowsOpen`.
- `SaveData`: `version = 3`, `saveReason`, `isAutoSave`, `readMailboxes`, `secondsUntilStorm`, `stormExpeditionTime/stormNextStormAt/stormPeakStart/stormActive/stormTimeLeft/stormIntensity/stormVisual`, `isTutorialCompleted`, `shownHints`.
- `WorldBootstrap.CreateSaveData` заполняет все поля (включая `Mailboxes[i].Read`, `StormManager.CaptureNetworkState()`, `ShownHints`); `ApplySaveData` восстанавливает поворот фургона (v3), почтоматы, таймер/фазу бури через `StormManager.ApplyNetworkState`, `IsTutorialCompleted`, `ShownHints`, вызывает `Tutorial.OnSaveApplied`, `ContextHints.OnSaveApplied`, `AutoSave.ResetTimer`. `PlayerRig.RestoreFromSave` вызывает `RestoreEquipmentAndSurvival` ПОСЛЕ `SpawnAt`, чтобы O₂/фильтр/RAD не сбрасывались.

### `TutorialManager.cs`
- Панель «Бортовой инструктаж» на отдельном Canvas `sortingOrder = 90` (под UI 100/крафтом 150/паузой 300), фон `PanelBg` alpha 0.82, `raycastTarget = false` (управление не блокируется).
- 4 шага: `ОСНОВЫ И ГЕРМЕТИЧНОСТЬ`, `РЕСУРСЫ И КРИСТАЛЛЫ`, `ВЕРСТАК И КРАФТ`, `ЦЕЛЬ МАРШРУТА`; кнопки «ДАЛЕЕ → / ЗАВЕРШИТЬ» и «ПРОПУСТИТЬ ОБУЧЕНИЕ (F1)»; `F1` в `Update` → `SkipTutorial()`.
- `Initialize(WorldBootstrap)` запускает обучение только если `world.IsTutorialCompleted == false`; `NextStep`, `SkipTutorial`, `CompleteTutorial` (ставит `IsTutorialCompleted = true`, сохраняет через `AutoSave.SaveNow("tutorial", false)`), `ReplayTutorial()` (для кнопки паузы), `OnSaveApplied(bool)`, `NotifyCrystalPicked()`, `NotifyCheckpointActivated(int)`; авто-переходы: вход в броневик (шаг 1→2), подбор кристалла (2→3), открытие верстака (3→4), следующий чекпоинт (завершение).
- Публичные диагностики: `IsActive`, `CurrentStep`, `IsPanelVisible`, `PanelBackgroundAlpha`, `StepTitleText`, `StepBodyText`, `StepCounterText`, `SkipButton`, `NextButton`.

### `ContextHintManager.cs`
- Константы id: `first_crystal`, `low_oxygen`, `low_battery`, `storm_warning`, `quirk_fuse`; `HintDurationSeconds = 5.5f`.
- `ShowHint(id, text)` — строго один раз за сессию (проверка `world.ShownHints`), добавляет id в `world.ShownHints` и вызывает `GameUI.ShowAssistantHint(id, text, 5.5f)` (панель «БОРТОВОЙ АССИСТЕНТ · КОНТЕКСТНАЯ ПОДСКАЗКА» слева сверху под целью, `CanvasGroup` плавное появление 0.18 с / затухание 0.45 с).
- Триггеры в `Update`: `NotifyPickedUp("crystal")` из `WorldBootstrap.FootInteract`; `Player.OxygenPercent < 0.25`; `Van.Power.chargePercent < 25`; `world.StormWarning && !StormActive`; `Van.Power.QuirkActive`.

### `ItemTooltipSystem.cs`
- `ItemTooltipData { Id, Name, Category, Description, Usage }`; `ItemTooltipDatabase.Get(id, fallbackName)` — 21 предмет (ресурсы, экипировка, инструменты, компоненты/снаряжение верстака).
- `UiTooltipTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler`: поля `ItemId`, `DisplayNameFallback`, `TargetOverride`, `SetItem(id, fallback)`, `OnPointerEnter/OnPointerExit`.
- `ItemTooltipSystem.Create()` из `WorldBootstrap.Start`; Canvas `sortingOrder = 250`; `PanelSize = (440, 286)`; `ShowItem`, `HideFor`, `Hide`, `HideImmediate`; плавная альфа 0.12 с + масштаб 0.97→1; `ComputeAnchoredPosition(Rect targetScreenRect, out clampedX, out clampedY)` — справа от цели, при нехватке места слева, зажим в пределах 8 px от краёв экрана; `UsageAccent = (1, 0.82, 0.36)`, `CategoryColor` бирюзовый, `DescriptionColor` светлый.
- Триггеры: `GameUI.BuildInventory` — 20 слотов рюкзака, 5 быстрых слотов, 5 слотов экипировки (обновляются в `RefreshInventoryUI`); `CraftingPanel` — карточки рецептов (`CardView.Tooltip`) и большая иконка выбранного рецепта (`DetailTooltip`); `HideImmediate` при закрытии рюкзака/верстака.

### `PauseMenu`, `GameUI`
- `PauseMenu`: кнопка «ПОВТОРИТЬ ОБУЧЕНИЕ» (`ReplayTutorialButton`, `ReplayTutorial()` закрывает паузу и вызывает `world.Tutorial.ReplayTutorial()`).
- `GameUI`: `ShowAutoSaveIndicator/HideAutoSaveIndicator`, `ShowAssistantHint/HideAssistantHint`, `UpdateAssistantAndAutoSave()` в `Update`; публичные `AutoSaveIndicatorVisible/Text`, `AssistantHintVisible/Text/Id`.

### Тесты
- `SessionV019_AutoSave_Tutorial_ContextHints_And_Tooltips`: 4 шага и кнопки обучения, пропуск/повтор, `isTutorialCompleted` в JSON; 5 контекстных подсказок и `shownHints`; чекпоинт-сейв, поля SaveData v3, хост-авторитет, таймер 899→900 с и индикатор; `ApplySaveData`-восстановление и отсутствие повтора обучения/подсказок; тултипы рюкзака/экипировки/крафта, цвета, плавность и автопозиция.
- Итого **15/15 PlayMode**; `SetupAndTest` OK; Windows x64 — сборка успешна.


---

## 34. v0.20.0 — эргономика водительского места и приборной панели

### `VanRig` — приборная панель
- Константы: `DashboardTiltDegrees = 50f` (наклон по локальной X, 45–60°), `DashboardPanelWidth = 1.00f`, `DashboardPanelHeight = 0.22f`.
- `BuildDashboard`: корень `DashboardPanel` — `(-0.50, 2.28, 2.80)`, `Quaternion.Euler(50, 0, 0)`, `localScale = Vector3.one`. Лицевая пластина `PanelPlate` 1.00×0.22×0.03, акцентная линия на `y=0.102`, опорные кронштейны `DashBracketL/R` от торпедо.
- Все дочерние элементы (`HermeticPanel/Led/BarA/BarB`, `GeigerDial/Face/Tick/Needle/Hub`, `ChargeBack/ChargeSeg0..4`, `ToggleHeadlights`, `ToggleInteriorLights`) остаются детьми наклонённого корня: их локальные координаты XY — в плоскости панели, Z — небольшой вынос лицевой части; AimPoint/BoxCollider тумблеров (`VanInteriorInteractable`) вращаются вместе с панелью, Raycast-E работает без изменений.
- Панель сдвинута к водителю (`x=-0.50`) и приподнята: верхний край в кадре водителя на `viewport.y≈0.29`, нижняя дуга руля — `≈0.14`, низ лобового стекла — `≈0.31` (не перекрывает обзор).

### `VanRig` — руль и колонка
- Константы/ссылки: `SteeringWheelY = 2.08f` (было 2.30), `SteeringWheelZ = 2.60f` (было 2.52), `SteeringWheelRadius = 0.23f`, `SteeringWheelTransform`, `SteeringTiltTransform`.
- `SteeringTilt` — `(-0.68, 2.08, 2.60)`, `Quaternion.Euler(20, 0, 0)` (лицом к водителю, верх обода дальше к торпеде); `SteeringColumn` — `(-0.68, 1.96, 3.00)`, размер `(0.10, 0.10, 0.82)`, `Euler(20, 0, 0)` — уходит вниз/вперёд в торпедо и не торчит над щитком.
- `UpdateDriveArms`: плечи IK `(-0.68 ± 0.28, 2.22, 2.09)`; кисти/перехват считаются в `_wheelTilt`, поэтому радиус хвата и hand-over-hand сохранены.
- Вращение руля по-прежнему `_steeringWheel.localRotation = Quaternion.Euler(0, 0, -_steer * 140f)`; геометрия обода симметрична, зазор до панели при полном повороте ≥ ~0.02 м.

### Тесты и документация
- `ErgonomicsV020_DashboardTilt_WheelLower_Readability_And_Clearance`: наклон 50°, масштаб 1, все приборы/тумблеры в плоскости панели; позиция руля (Y 2.08, Z 2.60); в кадре водителя верх щитка выше верха руля и ниже стекла; приборы и тумблеры в viewport + Raycast-E; зазоры обода/кистей до щитка при руле в упоре и зазор до подушки сиденья; гермозамок и разгон после изменений.
- Обновлены скриншоты `van_cockpit.png`, `van_cockpit_steer.png`, `van_dashboard.png`; итого **16/16 PlayMode**.


---

## 35. v0.21.0 — механические кнопки/тумблеры (ЛКМ-Raycast), центральная консоль, форсаж, гудок и сеть

### `CockpitInteractiveButton.cs`
- `CockpitButtonId { Headlights, InteriorLights, SideDoor, EmergencySeal, ResetElectronics, Boost, Horn }`, `CockpitButtonMode { PushButton, ToggleLever }`.
- Поля: `Van, Id, Mode, HintText, Label, PressPart, PressLocalDelta (0,0,0.014), PressHoldSeconds=0.07, PressReturnSeconds=0.14, LedRenderer, LedOnMat, LedOffMat, LinkedInteractable`.
- Свойства: `Collider`, `PressCount`, `Press01`, `IsLedOn`, `IsPressedVisual`, `PressRestLocalPosition`.
- `Configure(...)` берёт/создаёт `BoxCollider`, запоминает исходную позицию подвижной части; `Press()` → `PressCount++`, `StartPressAnimation()`, `Van.ExecuteCockpitButton(this)`; `ApplyNetworkState(pressCount, playClick=true)` при увеличении счётчика запускает анимацию и 3D-клик через `Van.PlayCockpitClick`; `SetLed(bool)` меняет `sharedMaterial`; `Update()` плавно двигает `PressPart` по `PressLocalDelta` и возвращает обратно.
- `RuntimeKit.Layers.Cockpit = 15` (в `PrototypeSetup.SetupLayers` слой 15 «Cockpit»); существующие тумблеры фар/салона остаются на `Interactable` (E-Raycast v0.17 сохранён).

### `VanRig` — центральная консоль и действия
- `BuildCockpitConsole`: `CenterConsolePanel` в `(0.45, 2.28, 2.80)` с наклоном 50°, пластина 0.84×0.22, 5 кнопок `BuildCockpitConsoleButton`: `SideDoor` (жёлтая), `EmergencySeal` (красная, 0.074 м), `ResetElectronics` (бирюзовая), `Boost` (синяя), `Horn` (светло-жёлтая) + 3D-подписи `AddCockpitLabel` (TextMesh, `Sprites/Default`, поворот Y=180 + scale.x=-1, лицом к водителю) и LED.
- Коллайдер кнопки: `BoxCollider` isTrigger, центр `(0,0,-0.014)`, размер `(d+0.024, d+0.030, 0.032)`, слой `Cockpit` — компактный, чтобы соседние кнопки не перекрывались при обзоре сбоку.
- `FindAimedCockpitButton(Camera cam, 4f)`: `Physics.RaycastNonAlloc` по маске `Cockpit | Interactable`, выбирает ближайший `CockpitInteractiveButton`.
- `ExecuteCockpitButton`: `Headlights/InteriorLights` → `ToggleHeadlights/ToggleInteriorLights` (штатная энергия/свет + клик); `SideDoor` → `ToggleDoorFromInside()`; `EmergencySeal` → `EmergencySealAllWindows()`; `ResetElectronics` → `ResetElectronics()`; `Boost` → `TryActivateBoost()`; `Horn` → `PlayHorn(true)`.
- `UpdateAutoDoor`: `inside = InVan || Driving` → ручной режим двери работает и с водительского места (дверь/трап не закрываются автотаймером).
- Форсаж: `BoostChargeCost=8%`, `BoostMinChargePercent=20%`, `BoostDurationSeconds=2.5`, `BoostCooldownSeconds=5`, `BoostThrustMultiplier=1.75`; `VehiclePowerSystem.TrySpendCharge(percent)`; в `FixedUpdate` при `BoostActive` тяга ×1.75 (+доп. импульс 0.35·DriveForce·0.25), предельная скорость ×1.18; таймеры в `Update`; `BoostCount/BoostTimeLeft/BoostCooldownLeft/BoostActive`.
- Клаксон: `BuildVehicleAudio` создаёт `HornAudio` 3D-источник (`spatialBlend=1`, `minDistance=4`, `maxDistance=60`, группа SFX, `pitch=0.62`, клип `SfxId.Horn` из `Assets/Audio/Vehicle/horn.wav`); `PlayHorn(countLocal)` увеличивает `_hornCounter` и запускает клип; `HornCount/HornSounding/HornTimeLeft`.
- `UpdateCockpitButtonVisuals()` вызывается в `Update`, `ExecuteCockpitButton`, `ApplyVehicleNetworkState`, `BuildVehicleSystems`: LED фар/салона/двери/герметизации/сброса/форсажа/гудка.
- Сеть: `VehicleNetworkState + cockpitSynced, sideDoorClosed, buttonPressCounters[], boostTimeLeft, boostCooldownLeft, boostCount, hornCounter`; `CaptureVehicleNetworkState` заполняет; `ApplyVehicleNetworkState` при `cockpitSynced` применяет дверь, счётчики (анимация+клик), форсаж, гудок (при росте счётчика — 3D-звук), затем `UpdateVehicleSystems/UpdateCockpitButtonVisuals`. `WorldBootstrap.ApplySaveData` передаёт `cockpitSynced = version>=3, sideDoorClosed`, `buttonPressCounters=null` (без ложных кликов при загрузке).
- `PlayerRig`: в `UpdateDriving` и ветке `_passengerSeated` — `Van.FindAimedCockpitButton(cam, 4f)`, `UI.ShowPrompt(btn.GetHint())`, ЛКМ (`Mouse.current.leftButton.wasPressedThisFrame`) → `btn.Press()`; публичные `AimedCockpitButton(Camera)`, `TryClickAimedCockpitButton(Camera)`, `PassengerSeated`.

### Аудио
- `Assets/Audio/Vehicle/horn.wav` — CC0 OpenGameArt `bicycle-horn-1.wav` (pitch 0.62 в 3D-источнике); `SfxId.Horn` добавлен в `SfxSynth`, `AudioAssetSetup.EnsureLibrary` (`AudioLibrary` теперь sfx=24, missing=0), лицензия в `Assets/Audio/LICENSES.md`.

### Тесты
- `CockpitV021_MechanicalButtons_MouseRaycast_Actions_And_Network`: 7 кнопок/коллайдеров/подсказок/подписей; из кресла водителя — дверь/трап с прожиманием/SFX/LED, тумблеры фар/салона, аварийная герметизация, сброс сбоя, форсаж (заряд/порог/перезарядка), клаксон (3D/SFX/60 м); из кресла пассажира — Raycast и нажатие; сетевой снимок/применение: дверь, шторки, счётчики анимаций, клик, LED, гудок, форсаж.
- Итого **17/17 PlayMode**; `SetupAndTest` OK; Windows x64 — сборка успешна.


---

## 36. v0.22.0 — Animator персонажа, предметы в руках (1-е/3-е лицо) и сетевая синхронизация

### `AnimatorAssetSetup.cs` + `Resources/Prototype/Anim`
- `EnsureAnimatorAssets()` (вызывается из `SetupAndTest`, `CreateSceneMenu`, `BuildWindows`; меню «Lunar Van → Анимации — пересоздать контроллер персонажа»).
- Клипы (локальные повороты `ArmL`, `ArmR`, `LegL`, `LegR`, `LegL/LegLKnee`, `LegR/LegRKnee`): `Idle`, `WalkForward/Backward/Left/Right`, `RunForward/Backward/Left/Right`, `Jump`, `Land`.
- `PlayerLocomotion.controller`: параметры `VelocityX` float, `VelocityZ` float, `Sprint` bool, `IsGrounded` bool, `Jump` trigger, `Land` trigger. Blend Tree `SimpleDirectional2D` (`blendParameter=VelocityX`, `blendParameterY=VelocityZ`): Idle (0,0), Walk по радиусу 1, Run по радиусу 2. Состояния: `Locomotion` (default), `Jump`, `Land`; переходы Locomotion→Jump (Jump), Jump→Land (IsGrounded=true), Land→Locomotion (exit 0.72), Land→Jump (Jump).
- `PlayerBody.Build` добавляет `Animator` и загружает контроллер через `Resources.Load<RuntimeAnimatorController>("Prototype/Anim/PlayerLocomotion")`; при отсутствии — процедурный fallback.

### `PlayerBody.cs`
- `AnimateLocomotion(velocityX, velocityZ, speed, grounded, sprint, justJumped, justLanded, dt)`: при `AnimatorReady` ставит `SetFloat("VelocityX/Z")`, `SetBool("Sprint")`, `SetBool("IsGrounded")`, `SetTrigger("Jump"/"Land")`, считает `JumpAnimCount/LandAnimCount`; иначе вызывает `AnimateProcedural`.
- `Animate` совместимо делегирует в `AnimateLocomotion`/fallback. `RightHandSocket` — дочерний `_elbowR` в точке перчатки для ThirdPersonHandSocket.

### `FootstepSystem.cs`
- Sprint: `strideLen = 1.65` (было 1.9) — шаги бега чаще и синхронны с анимацией.
- `PlayLanding()`: `DetectSurface()` + `Sfx.RandomFootstep(surface)`, pitch 0.84–0.96, громкость ×1.12, LowPass/реверб для кабины, `LandingCount/LastLandingSurface`.
- `PlayRemoteLanding(Transform/Vector3, SurfaceType)` — 3D-звук приземления удалённого игрока (SFX).

### `HandItemVisualizer.cs` / `HandItemModels`
- `HandItemModels.ResolveKey`: `scanner|laser_cutter → laser_cutter`, `multitool|minidrill → minidrill`, `pickaxe`, `crystal`, `rad_filter`, `repair_kit`, остальные id — собственные/универсальная модель. `Build(itemId, parent, name)` создаёт 3D-примитивы в локальных осях +Z без коллайдеров.
- `InitializeLocal(PlayerRig, Camera, PlayerBody)`: `FirstPersonHandSocket` — дочерний камеры в `(0.34,-0.27,0.52)` (правый нижний угол, не перекрывает прицел), `ThirdPersonHandSocket` — дочерний `body.RightHandSocket`, `SetActive(false)` у локального игрока. `RefreshNow()` опрашивает `Inventory.SelectedQuickItem()`.
- `CreateRemote(PlayerBody, itemId)` / `InitializeRemote`: только `ThirdPersonHandSocket` активен, `FirstPersonSocket=null`.
- `ApplyNetworkItem(itemId, useCounter)`: при смене id мгновенно пересоздаёт/убирает модель (`DestroyModel` сначала `SetActive(false)`), при росте счётчика запускает анимацию использования.
- `UpdateFirstPerson`: `MoveBlend` по скорости/опоре, `_bobPhase` (7.5 ходьба / 11.5 бег), `BobOffset = (sin*0.014, |cos|*0.011, 0) * MoveBlend`, `SwayEuler` из дельты поворота камеры, `PlayUseAnimation()` → `UseCounter++`, `_useTimer=0.36`, выпад/удар сокета; модель видна только при `Mode==OnFoot`, не в `Driving`/респавне.
- `UpdateRemote`: анимация использования на 3-м лице, скрытие сокета при пустых руках.

### `PlayerRig.cs`
- В `Create` создаётся `HandItems` и `InitializeLocal(p, cam, p._body)`.
- `UpdateOnFoot`: прыжок → `_jumpAnimPending`, `JumpCount++`; приземление → `LandCount++`, `LastLandingSurface = Footsteps.DetectSurface()`, `Footsteps.PlayLanding()`, `_landAnimPending`; ЛКМ сканером → `HandItems.PlayUseAnimation()`.
- `UpdateBody`: для OnFoot считает локальные `VelocityX/VelocityZ` (нормировка ходьба=1, бег=2), `IsSprinting`, `IsGrounded`; для InVan — ходьба по салону; вызывает `_body.AnimateLocomotion(...)` и сбрасывает pending-триггеры.
- `PlayerNetworkState { position, rotation, velocityX, velocityZ, sprint, isGrounded, jumpCounter, landCounter, handItemId, handUseCounter }`; `CaptureNetworkState()`/`ApplyNetworkState()` обновляют Animator (включая триггеры по счётчикам), `HandItems.ApplyNetworkItem(...)` и проигрывают `PlayRemoteLanding` при новом приземлении.
- Публичные свойства: `HandItems`, `Body`, `MoveSpeed`, `IsSprinting`, `JumpCount`, `LandCount`, `LastLandingSurface`.

### Тесты
- `PlayerV022_Animator_BlendTree_HandItems_Landing_And_Network`: параметры/11 клипов Animator, Blend Tree движение конечностей (maxDelta ≈ 22°), Jump→Land состояния; Sprint VelocityZ 1→2, шаги, звук приземления по поверхности; локальные сокеты/модели, Bobbing/Sway/Use, смена слотов, исчезновение при расходе кристалла; удалённый игрок (ThirdPersonHandSocket на правой кисти, laser_cutter/pickaxe/crystal/rad_filter/minidrill/repair_kit, пустые руки); PlayerNetworkState capture/apply.
- Итого **18/18 PlayMode**; `SetupAndTest` OK; Windows x64 — сборка успешна.


---

## 37. v0.23.0 — Кристаллические жилы, инструменты добычи, мини-буровая и сеть

### `CrystalVein.cs`
- `MiningTools`: id `laser_cutter`, `reinforced_cutter`, `pickaxe`, `minidrill`; `IsHandTool/IsLaser/TickInterval/Damage/BonusYield/DisplayName` (резак 5 урона / 0.16 с, усиленный 10 / 0.16 с и бонусный осколок, кирка 9 / 0.42 с).
- `CrystalVein.Initialize(world, index, rockBase, core, segments, maxDurability)`: клонирует материалы кристаллов (уникальный Emission на жилу), собирает части `Part` (позиция/масштаб/Emission), создаёт `VeinSparks` (Particle System, `Emit` в точке контакта, родитель — `GeneratedRoot`, чтобы не искажать габариты декора), гарантирует ≥3 боковых сегмента.
- `ApplyHit(damage, worldHitPoint, hitDir, bonusYield, toolId)`: уменьшает `Durability`, запускает тряску (`ShakeCount`, `_shakeTime`), `EmitSparks`, пересекает пороги `(1 - Durability01) * 4` (75/50/25/0%); `CrossStage` откалывает `Part`/создаёт процедурный куб, `SpawnDroppedShard` добавляет `BoxCollider` + `Rigidbody` + импульс, `CrystalShardPickup.Init`; при 0% `FinalizeDepleted` скрывает кристаллы, гасит свет, оставляет `RockBase`.
- `Update`: плавно ведёт `VisualScaleFactor` к `Lerp(0.38,1,Durability01)` (0 при выработке) и `EmissionFactor` к `Lerp(0.10,1,Durability01)`, применяет `Vector3.Lerp` к масштабу, `_EmissionColor = BaseEmission * EmissionFactor`, микро-тряску к `BasePos`; спит при стабильном состоянии.
- `CrystalShardPickup`: падает с физикой, при касании/через 2.4 с вызывает `World.RegisterMiningShard(go, count, pos)` (создаёт `WorldPickup` «Кристалл» для E) и играет `SfxId.CrystalClink` (SFX).
- Сеть: `CrystalVeinNetworkState { index, durability, maxDurability, droppedStages, droppedShards, shakeCounter, depleted }`; `CaptureNetworkState()`/`ApplyNetworkState(s)` — применяет прочность, досоздаёт недостающие осколки по стадиям (`CrossStage(..., fromNetwork:true)`), запускает тряску/искры по счётчику.

### `CrystalDrill.cs`
- `CrystalDrill.Create(parent, world, target, position, lookDir, index)` / `CreateRemote(parent, world, target, state)`; модель: плита, тренога, мотор, редуктор, вращающийся `Bit` с лопастями/наконечником, `DrillLight`, `DrillDust` (Particle System, конус от `ContactPoint`), `AudioSource` (loop `SfxId.DrillLoop`, `AudioManager.Route(..., AudioChannel.Sfx)`).
- `Simulate(dt)`: активный бур расходует `ChargeDrainPerSecond = 8` %/с, каждые `TickSeconds = 0.2` с наносит `DamagePerSecond * TickSeconds = 2` урона через `Target.ApplyHit(..., "minidrill")`, инкрементит `WorkCounter`; при `Charge <= 0` → `IsDepleted`, при `Target.Depleted` → `VeinDepleted`, оба останавливают `SetDrillingVisual(false)` (частицы/звук/свет выкл). `AdvanceSimulation(seconds)` — шагами 0.05 с для тестов; `SetCharge(v)`.
- `UpdateVisual(dt)`: вибрация `ModelRoot.localPosition = base + vib` (`VibrationOffset`), вращение `Bit` (`_spin`), позиция `DrillDust` в точке контакта; в покое модель возвращается в базу.
- Сеть: `CrystalDrillNetworkState { index, targetVeinIndex, position, rotation, active, depleted, veinDepleted, charge, maxCharge, workCounter }`; `CaptureNetworkState()`/`ApplyNetworkState(s)` (позиция/поворот, заряд, флаги, визуал/звук, фаза вращения по `workCounter`).

### `MiningToolFx.cs`
- Компонент игрока: `LineRenderer MiningLaserBeam` (цвет бирюзовый у резака/оранжевый у усиленного, `ShowBeam(from, to, color)`, `_beamTimer` 0.14 с), `ParticleSystem MiningSparks` (`EmitSparks(point, count, color)`), `AudioSource ToolAudio` (loop `SfxId.MiningLaserLoop`, группа SFX), `PlayImpact(point, toolId)` (`SfxId.PickaxeHit` для кирки, `SfxId.MiningLaserImpact` для резака, `Sfx.PlaySpatial`).

### `PlayerRig.cs`
- Поля/свойства: `_miningFx`, `MiningHitCount`, `LastMinedVein`, `MiningHeld`, `LaserBeamActive`, `MiningSparksEmitted`.
- `UpdateMiningTool(dt)` (вызывается из `UpdateOnFoot`): если выбран ручной инструмент и `Mouse.leftButton.isPressed` — `FindAimedVein(6.5f, out hitPoint)` (Raycast `Prop|Terrain|Van`), луч/искры/звук резака, тик урона `TickInterval`; `StopMining()` при смене режима/предмета/отпускании. `MineAimedVein(toolId, maxDistance)` — публичный удар для тестов; `ApplyMiningHit` вызывает `vein.ApplyHit(Damage, ..., BonusYield)`, `HandItems.PlayUseAnimation()`, `PlayImpact`.
- В `Create` создаётся `MiningToolFx`. `Update()` при `Mode != OnFoot` вызывает `StopMining()`.

### `WorldBootstrap.cs`
- Поля `_veins`/`_drills`, публичные `CrystalVeins`/`CrystalDrills`; очистка в `BuildExpedition`.
- `AttachVein(frame, core, rockBase, segments, maxDurability)`: слой `Prop`, добавляет `CrystalVein`, `Initialize`, регистрирует. Вызывается для `CrystalField_*` (новая `CrystalCore`, сегменты `Shard*`/`ShardSmall*`, прочность 100) и `BuildCrystalCluster` (`RiftCrystal_*`/`BigCrystal_*`, прочность 120) без изменения последовательности спавнеров/ресурсов.
- `NearestActiveVein(pos, maxDist)`, `RegisterMiningShard(go, count, pos)` → `WorldPickup` «Кристалл», `SpawnDrillAt(vein, playerPos)` (дистанция 1.9 м от жилы, взгляд на жилу), `FindVeinByIndex/FindDrillByIndex`.
- `FootPrompt`: при выбранной мини-буровой в руках и жиле ≤5,5 м — «E — установить мини-буровую установку у жилы (прочность N%)»; после предметов — подсказка «Кристаллическая жила · прочность N% · ЛКМ — добывать резаком/киркой» (приоритет почтомата/терминала/предмета сохранён).
- `FootInteract`: при выбранной `minidrill` и жиле ≤5,5 м списывает предмет, ставит `CrystalDrill`, обновляет руку, тост; затем обычный подбор.
- Сеть: `MiningNetworkState { veins[], drills[] }`, `CaptureMiningNetworkState()`, `ApplyMiningNetworkState(state)` (жилы по `index`, существующие буры обновляются, отсутствующие создаются через `CrystalDrill.CreateRemote`).

### Ассеты и UI
- `Assets/Audio/Mining/*.wav` (6 клипов, CC0-собственные): `mining_laser.wav`, `mining_laser_hit.wav`, `pickaxe_hit.wav`, `crystal_clink.wav`, `crystal_break.wav`, `drill_loop.wav`; `SfxId`: `MiningLaserLoop`, `MiningLaserImpact`, `PickaxeHit`, `CrystalClink`, `CrystalBreak`, `DrillLoop`; назначены в `AudioAssetSetup.EnsureLibrary` (SFX=30, missing=0).
- Рецепты (`PrototypeSetup.CreateRecipeAssets` + `CraftingSystem.CreateRuntimeFallbackRecipes`): `laser_cutter` (2 metal_scrap), `reinforced_cutter` (alloy+crystal+energy_cell), `minidrill` (2 alloy+2 energy_cell+crystal), всего 11 (3 компонента + 8 снаряжения/инструментов); иконки `Assets/Resources/Prototype/Icons/{laser_cutter,reinforced_cutter,minidrill}.png`; `ItemTooltipDatabase` дополнен `laser_cutter`, `pickaxe`, `reinforced_cutter`, `minidrill`.
- `CraftingPanel`: карточки 498×100, gap 5, иконка 56, компактные строки — каталог из 11 рецептов помещается в 742 px.
- `HandItemVisualizer`/`HandItemModels`: `ResolveKey("reinforced_cutter") = "reinforced_cutter"`; модель twin-излучателя; масштабы `minidrill` 0.76, `reinforced_cutter` 0.92.
- `RuntimeKit.MarkStaticTree`: потомки `CrystalVein` не помечаются Static (тряска/откол/масштаб), корень остаётся Static для LOD/декора.

### Тесты
- `MiningV023_CrystalVeins_Tools_Drill_Crafting_And_Network`: 143 жилы (96 полей + 47 кластеров), состав/коллайдеры/искры; рецепты/иконки/тултипы; крафт стартового резака; Raycast-добыча (урон, тряска, искры, луч, SFX, рука, масштаб/Emission), откол на 75%, падение/Rigidbody/подбор осколка; полная выработка (4 осколка, только порода); усиленный резак (10 тиков, 8 осколков); кирка (9 урона); крафт и установка мини-буровой по E (заряд, вибрация, частицы, SFX, автооткол 4 осколков, остановка по заряду); сетевые снимки жил/буров и удалённая активная установка.
- Обновлены проверки каталога в `Crafting_Workbench...` (11 рецептов, 8 снаряжения/инструментов, 11 карточек). Итого **19/19 PlayMode**; `SetupAndTest` OK.


---

## 38. v0.24.0 — Лобовые бронешторки, герметизация и ретро-экран «Радар / Ночное видение»

### `FrontArmorShutter.cs`
- `Init(VanRig, Moving, ClosedLocal, OpenLocal)`: по умолчанию `IsOpen=false`, `_anim=0`, створки в `ClosedLocal`; `OpenScale = (1, 0.07, 1)` — при подъёме створки подтягиваются/складываются в кожух крыши.
- `Toggle()` → `SetOpen(!IsOpen, true)`; `SetOpen(open, playSound)` меняет состояние, звук `SfxId.FrontShutter` (3D, SFX, pitch 1.02/0.94), вызывает `Van.OnFrontShutterChanged()`; `SetOpenImmediate(open)` — без анимации (старт/телепорт).
- `Update`: `_anim = MoveTowards(_anim, target, dt * 1.55)`, SmoothStep `k`, `Moving.localPosition = Lerp(ClosedLocal, OpenLocal, k)`, `Moving.localScale = Lerp(one, OpenScale, k)`.
- Геометрия в `VanRig.BuildFrontArmorShutter`: корень `FrontArmorShutter` `(0, 2.62, 3.455)` с триггер-коллайдером `3.06×1.08×0.22` слоя `Window`; `ShutterLeaves/LeafL|LeafR` (плита 1.48×1.02, рёбра, 3 ламели, жёлтая полоса, болты, сварные швы); `ShutterHood`/`ShutterHoodCap`/`ShutterHoodStripe`/болты над стеклом.

### `CockpitRadarScreen.cs` + `Resources/Shaders/RadarNightVision.shader`
- `Setup(VanRig, monitorRoot, screenTransform, screenRenderer, compassArrow, statusLabel, powerButton)`: создаёт `RenderTexture 200×150 ARGB32` (`FilterMode.Point`, mip off), камеру `RadarBumperCamera` (child корпуса, local `(0,1.55,4.72)`, Euler `(8,0,0)`, `enabled=false`, `targetTexture=RT`, `fov=64`, `near=0.1`, `far=22`, `clearFlags=SolidColor`, `allowHDR/MSAA=false`, `cullingMask = Terrain|Prop|Default|Interactable`), материал `Resources.Load<Shader>("Shaders/RadarNightVision")` (fallback URP Unlit/Sprites).
- `SetOn(on, playSound, fromNetwork, showToast)`: требует `Power.HasPower`, при включении сразу `RenderRadarFrame()`, `playSound` — `SfxId.ToggleClick` (SFX), уведомляет `Van.OnRadarScreenChanged()`, плавное питание `_power01`.
- `Update`: при `IsOn && !Power.HasPower` выключается; `StormNoise → World.StormIntensity`; `_power01 → IsOn`; `UpdateCompass`; при `IsOn` таймер по `Time.unscaledDeltaTime`, один `RenderRadarFrame()` на `FrameInterval = 1/16 c`.
- `RenderRadarFrame`: сохраняет `RenderSettings.fog/fogMode/fogDensity/fogColor/start/end`, ставит `fog=false`, вызывает `RadarCamera.Render()` в RT, восстанавливает туман; `FogBypassedInLastRender`, `LastBypassedFogDensity`, `RenderCount++`, `LastRenderTime`, `ActiveRenderFps`, `NoiseLevel = Clamp01(0.22 + 0.48*StormNoise + jitter)`; `ApplyMaterial` передаёт `_MainTex,_Tint(0.42,1,0.52), _Brightness 1.15, _NoiseAmount, _ScanStrength 0.40, _Storm, _Power, _Frame`.
- `UpdateCompass`: `Van.World.TryGetNextCheckpointTarget(...)`; угол `-Atan2(local.x, local.z) * Rad2Deg`; `CompassArrow` (две светящиеся детали + центр) видна при `IsOn && HasCompassTarget`, `localRotation = Euler(0,0,CompassAngle)`.
- Шейдер: бочкообразная дисторсия UV, яркость+контурный фильтр по соседям 1/200×1/150, scanlines (`sin(y*150 + t*3.5)`), ползущая полоса, зерно `hash(floor(uv*RT)+Frame*19)`, разрывы строк в бурю (`_Storm`), виньетка, затемнение промежутков scanlines, тёмная статика при `_Power=0`.

### `VanRig.cs` / `VanInterior` / `CockpitInteractiveButton.cs` / `VehiclePowerSystem.cs`
- Поля/свойства: `_frontShutter`, `_radarScreen`, `FrontShutter`, `FrontShutterOpen`, `FrontShutterOpenAmount`, `FrontShutterTransform`, `RadarScreen`, `RadarScreenOn`, `RadarCamera`, `RadarRenderTexture`, `RadarMonitorRoot`; `WindowCount = _armorWindows.Count + 1 = 7`, `OpenWindowCount` учитывает лобовые, `WindowRadiationFraction = OpenWindowCount / 7`, `CabinHermetic` без изменений (`OpenWindowCount == 0`).
- `BuildVisuals` вызывает `BuildFrontArmorShutter` сразу после стёкол и `BuildRadarMonitor` после `BuildDashboard`/`BuildCockpitConsole`; в блоке восстановления слоёв `_frontShutter.gameObject.layer = Layers.Window`.
- `BuildRadarMonitor`: `RadarMonitor` — child `_dashboardRoot` `(0.045, 0.182, -0.075)` (наклон 50° сохраняется); детали `Cabinet`, `BackCover`, `Bezel`, `ScreenRecess`, `Hood`, `BracketL/R`, `Vent0..3`, `ChinLed`, `Screen` (mesh `BuildRadarQuadMesh(0.253,0.19)`, нормаль −Z, прямые UV), `CompassArrow` (`Shaft`, `Tip`, `CenterDot`), `RadarStatus` (TextMesh), кнопка `CockpitButtonId.RadarPower` (`BuildCockpitConsoleButton`, hint `[ЛКМ] Экран радара / ночное видение`, label `РАДАР`, слой Cockpit). `AddCockpitLabel` теперь возвращает `TextMesh`.
- `ExecuteCockpitButton`: `case RadarPower` → `PlayCockpitClick` + `ToggleRadarScreen()`. `UpdateCockpitButtonVisuals`: `RadarPower → RadarScreenOn`. `EmergencySealAllWindows`: закрывает все боковые + при необходимости `_frontShutter.SetOpen(false,true)`, счётчик `closed` включает лобовые; вызывает `UpdateCockpitButtonVisuals`.
- `ToggleFrontShutter/SetFrontShutterOpen/OnFrontShutterChanged`, `ToggleRadarScreen/SetRadarScreenOn/OnRadarScreenChanged`.
- `VehiclePowerSystem`: `radarDrainPerSecond = 0.04f`; в `Tick` при `Van.RadarScreenOn` добавляется к `drain` (учитывается в `LastDrainPerSecond`).
- `VehicleNetworkState`: `v024Synced`, `frontShutterOpen`, `radarScreenOn`; `Capture` заполняет, `Apply` при `v024Synced` применяет `SetOpen(..., false)` и `SetOn(..., false, true, false)`. `VanSave`/`WorldBootstrap.CreateSaveData/ApplySaveData` сохраняют/восстанавливают эти поля.
- `WorldBootstrap.TryGetNextCheckpointTarget(fromPos, out target)` — первый неактивный чекпоинт, иначе терминал/площадка.

### `PlayerRig.cs`
- `FindAimedFrontShutter()` — Raycast 6.5 м по `1<<Layers.Window`, `GetComponentInParent<FrontArmorShutter>()`; `FrontShutterPromptText` — «E — открыть/закрыть лобовые бронешторки».
- `UpdateOnFoot`: ветка `aimedFront` перед боковыми окнами (снаружи).
- `UpdateInVan`: приоритет `верстак → боковое окно → интерактивная точка (тумблеры/кресла/генератор/щиток) → водительское место → дверь → лобовые шторки` — чтобы E у приборки/двери не перехватывалось шторками позади; E по лобовому переключает `FrontArmorShutter.Toggle()`.
- `ToggleHelmetInVan` и `CanRemoveGearNow`: требуют `Van.OpenWindowCount == 0` (все боковые и лобовые шторки закрыты), не только в бурю.

### Ассеты/UI
- `Assets/Audio/Vehicle/front_shutter.wav` (0.95 с, CC0-собственный: низкий гул механизма, скрежет, финальный металлический удар); `SfxId.FrontShutter` в `SfxSynth.cs`, `AudioAssetSetup.EnsureLibrary` (`sfx=31, missing=0`).
- `Assets/Resources/Shaders/RadarNightVision.shader` — шейдер ночного видения/сканлайнов (лежит в Resources, чтобы попасть в билд).
- `CockpitButtonId.RadarPower = 7`.

### Тесты
- Новый `CockpitV024_FrontArmorShutters_And_RadarNightVision_Screen_Network`: сохранность наклона 50°/руля 2.08/2.60/6 боковых окон; геометрия и закрытость лобовых шторок, слой/коллайдер/звук; вход в салон, Raycast-E по стеклу, открытие/подъём под козырёк, звук `FrontShutter` в SFX; герметичность 1/7, красный мигающий гермозамок, радиация/StormLeak/запрет снятия шлема, закрытие → зелёный/безопасно/шлем снимается; красная кнопка из-за руля закрывает боковые и лобовые; монитор на приборке, RT 200×150 Point, камера на бампере (z>4.4, far 22, маска без кузова/игрока, ручной рендер), шейдер/шум/сканлайны/зелёный тинт, кнопка `RadarPower`; включение ЛКМ, расход 0.04%/с, 16 FPS (≤20 кадров/с), обход тумана с восстановлением `RenderSettings.fog`, рост помех в бурю, стрелка-компас на следующий чекпоинт; выключение ЛКМ; сетевой снимок `v024Synced/frontShutterOpen/radarScreenOn` и восстановление.
- Обновлены старые тесты: `ArmoredWindows...` (доля 2/7 и 1/7, всего 7 шторок), `CockpitV021...` (8 кнопок, добавлена `RadarPower`). Итого **20/20 PlayMode**; `SetupAndTest` OK.


---

## 39. v0.25.0 — Энергосистема: расход на движение, низкий заряд/0%, заправка кристаллами и энергоячейками

### `VehiclePowerSystem.cs`
- Новые поля: `engineIdleDrainPerSecond = 0.006`, `engineDriveDrainPerSecond = 0.026`, `uphillDrainBonus = 0.30`, `crystalChargePercent = 22`, `energyCellChargePercent = 65`, `crystalRechargeSeconds = 1.2`, `lowBatteryWarningPercent = 20`, `lowBatteryBeepInterval = 3.5`.
- `SetDriveState(throttleInput, forwardSpeed, maxSpeed, uphill01, engineOn = true)` (вызывается `VanRig.UpdateVehicleSystems` до `Tick`): `Throttle01=|throttle|`, `DriveSpeed01=|speed|/maxSpeed`, `Uphill01=clamp01`, `EngineOn = engineOn && HasPower`, `EngineLoad01 = clamp01(0.55*Throttle01 + 0.45*DriveSpeed01)`, `EngineDrainPerSecond = EngineOn ? engineIdle + engineDrive*load*(1 + uphillBonus*uphill01) : 0`.
- `Tick(dt, stormActive, stormVisual)`: сначала докручивает `_pendingCharge` (`PendingCharge`) порциями `_rechargeRatePerSecond*dt` (пока идёт — `GeneratorGlow=1`, иначе плавно гаснет); затем суммирует расход `EngineDrainPerSecond + фары + салон + герметизация + радар`; обновляет `LowBatteryWarning`/`LowBatteryBeepCount`/`OnLowBatteryWarning`, проигрывает `SfxId.LowBatteryWarning` (3D SFX у приборной панели) при пересечении 20% и каждые 3.5 с; отслеживает переход в `!HasPower` (`OnBatteryDepleted`, тост). `EngineLocked => !HasPower`.
- `TryChargeFromCrystal(Inventory, out added)`: проверяет `100 - charge - pending > 0.5`, списывает 1 кристалл, добавляет `amount = min(22, room)`; 8% сразу в `chargePercent`, остальное в `_pendingCharge` (скорость `22/1.2 = 18.33 %/с`), `RechargeCounter++`, `LastRechargeType=1`, `GeneratorGlow=1`, `OnCrystalCharged`, `Sfx.PlaySpatial(SfxId.GeneratorCharge, GeneratorLocalAnchor, 0.85, 1.0)`.
- `TryChargeFromEnergyCell(Inventory, out added)`: списывает 1 `energy_cell`, мгновенно `+65%` (clamp 100), `PendingCharge` сбрасывается при полном баке, `RechargeCounter++`, `LastRechargeType=2`, `GeneratorGlow=1`, `OnCrystalCharged`, `SfxId.GeneratorCharge` pitch 1.22/volume 0.95.
- `PowerNetworkState { chargePercent, headlightsOn, interiorLightsOn, activeQuirk, quirkTimeLeft, generatorGlow, engineLocked, rechargeCounter, rechargeType }`; `CaptureState` заполняет; `ApplyState` применяет заряд/тумблеры/сбой/свечение, сбрасывает локальный pending, синхронизирует `LowBatteryWarning`/`_engineWasDead`/`RechargeCounter/Type`; при `rechargeCounter > prev` и `Van != null` — `GeneratorGlow = max(GeneratorGlow,1)`, `OnCrystalCharged`, `SfxId.GeneratorCharge` у клиента (звук/анимация заправки по сети).

### `VanRig.cs`
- Публичные: `EngineStalled/EngineLocked`, `EngineRunning`, `EngineLoad01`, `EngineDrainPerSecond`, `LastDriveDrainPerSecond`, `LowBatteryLed`, `EmergencyDashStrip`, `EmergencyDashLight`, `LowBatteryWarningActive`, `LowBatteryBlinkOn`, `EmergencyDashActive`, `TryChargeFromEnergyCell`; `MaxSpeed` — `public const float`.
- `ComputeUphill01(forwardSpeed)`: `SurfaceHeight` на ±3 м вдоль `transform.forward`, уклон `(hAhead-hBehind)/6`, знак по скорости/газу, `clamp01(climb/0.25)`.
- `UpdateVehicleSystems(dt)`: перед `Power.Tick` считает `forwardSpeed`, `uphill01`, `engineOn = InputEnabled && !_parked && !LaunchLocked && !Power.EngineLocked`, вызывает `Power.SetDriveState(...)`; обновляет `LowBatteryBlinkOn = low && Repeat(unscaledTime*2.4,1)<0.55`, материал `LowBatteryLed` (`DashLowBatteryOn/Off`), сегменты шкалы заряда мигают при `<=20%`; при `!Power.HasPower` включает `EmergencyDashStrip` (`DashEmergencyOn`) и `EmergencyDashLight` (intensity 0.32, enabled true), иначе выкл.
- `BuildDashboard`: материалы `DashLowBatteryOn/Off`, `DashEmergencyOn/Off`; объекты `LowBatteryLed` (local `(-0.132, 0.055, -0.03)`, сфера 0.026), `DashEmergencyStrip` (`(0,-0.102,-0.024)`, 0.96×0.010), `EmergencyDashLight` (Point, range 1.35, color `(1,0.32,0.14)`, intensity 0).
- `FixedUpdate`: `stalled = Power != null && Power.EngineLocked`; при `stalled` `drive=0` (включая форсаж) и `brake = max(brake, 12000)` на колесо — машина тормозит до остановки и не заезжает в горку; подвеска/боковое трение/руль не изменены.
- `Update`: при `Power.EngineLocked` обнуляет `_boostTimeLeft`. `UpdateVehicleAudio`: при `stalled` целевая громкость двигателя 0, `driving=false`.
- `PlayerRig.HandleVanInteractable` (Generator): при `chargePercent + PendingCharge >= 99.5` — «заряжена/идёт зарядка»; иначе `selectedCell = SelectedQuickItem()=="energy_cell"`, `hasCrystal`, `hasCell`, `useCell = hasCell && (selectedCell || !hasCrystal)`; для ячейки — подсказка `+65% мгновенно` и `TryChargeFromEnergyCell`; для кристалла — `+22% плавно` и `TryChargeFromCrystal`; иначе подсказка о необходимости кристалла/энергоячейки.
- `WorldBootstrap.DrivingPrompt`: при `Van.EngineStalled` — «Батарея 0% — двигатель заглушен. Выйдите (E) и зарядите у энергоприёмника…».

### Ассеты/UI
- `Assets/Audio/Vehicle/low_battery_beep.wav` (0.40 с, два коротких тона 880/660 Гц, CC0-собственный); `SfxId.LowBatteryWarning`; `AudioAssetSetup.EnsureLibrary` (`sfx=32, missing=0`).
- Энергоячейка (`energy_cell`) использует существующий рецепт верстака (Кристалл ×2 + Электроника ×1) без изменений.

### Тесты
- Новый `PowerV025_EngineDrain_LowBattery_Stall_Recharge_And_Network`: сохранность наклона 50°/руля 2.08/2.60/6 боковых+лобовых шторок/верстака/генератора/автосохранения; idle .006%/с vs динамика (низкая/высокая нагрузка, подъём +30%), оценка 8–12 минут на 100% (с фарами ~11.0 мин, с салонным светом ~8.3 мин), реальный расход при езде; порог 20% — событие/звук `LowBatteryWarning` через SFX, мигание `LowBatteryLed`; 0% — блокировка, фары/свет салона off, `EmergencyDashLight/Strip` on, остановка с 7.26 м/с, не едет с места, звук двигателя стихает, подсказка; заправка кристаллами (+22% плавно за 1.2 с, звук/свечение, очередь из 2 кристаллов), энергоячейкой (+65% мгновенно, выбор слота, звук/свечение), восстановление двигателя после заправки; сетевые `chargePercent`, `engineLocked`, `rechargeCounter/type`, `VehicleNetworkState`, удалённая заправка (свечение + звук SFX).
- Обновлён `VanV017...`: проверка плавной заправки кристаллом (+22%). Итого **21/21 PlayMode**; `SetupAndTest` OK.

---

## 40. v0.26.0 — Персонаж: кастомизация внешности и одежды, живое 3D-превью, профиль, сеть и 3D-никнейм

### `CharacterProfile.cs`
- `[Serializable] class CharacterProfile`: `nickname`, `build` (`BuildMin=0.85`, `BuildMax=1.15`), `skinTone`, `hairstyle` (`HairstyleCount=5`), `hairColor`, `faceStyle` (`FaceStyleCount=4`), `outfitStyle` (`OutfitStyleCount=4`), `clothColor`; `NicknameMaxLength=20`.
- `Current` (ленивая загрузка), `Load()` (JSON `PlayerPrefs["lv_character_profile"]`, запасное чтение `lv_char_*`; при первом запуске создаёт профиль со случайным `Пилот_XX` и сразу сохраняет), `Save(profile=null)`, `CreateDefault()`, `GenerateNickname()` (`Пилот_01`..`Пилот_99`), `Sanitize()` (непустой ник ≤20 символов без переводов строк, диапазоны/индексы), `Clone()`, `CopyFrom(other)`.
- Цвета: `SkinColor` (0 — тёмный, 0.5 — средний, 1 — светлый), `HairToneColor` (тёмный → каштан → рыжий → блонд → седина → белый), `ClothTintColor` (сталь → олива → бордо → песок → бирюза → графит), `ClothPantsColor` (48% к тёмному), `ClothAccentColor` (35% к белому); `SuitSleeveColor`, `SuitPantsColor` — прежние цвета скафандра. Названия: `HairstyleNames`, `FaceStyleNames`, `OutfitStyleNames`.

### `PlayerBody.cs` (расширение v0.26)
- Поля: `_torsoScaleParts` (`T/P/Scale`), `_topClothRenderers`, `_legClothRenderers`, `_hairVariants[5]`, `_outfitDetails[4]`, `_beardParts`, `_visorParts`, `_hairRoot`, уникальные материалы `_skinMat/_hairMat/_clothTopMat/_legClothMat/_civilAccentMat`, `_profile`, `World`; публичные `AppliedProfile`, `IsPreviewModel`, `NicknameTag`, `AppliedBuild`, `TorsoWidthScale`, `AppliedHairstyle/FaceStyle/OutfitStyle`, `CurrentSkinColor/HairColor/ClothColor`, `HairVisualActive`, `BeardVisualActive`, `VisorVisualActive`, `CivilianOutfitActive`.
- `BuildCustomization(...)` вызывается в `Build` после сборки экипировки: делает материалы уникальными (копии `new Material(...)`), заменяет материал торса/рукавов (`ArmL/ArmRUpper/Forearm`)/брюк (`LegL/LegR Thigh/Shin`)/кожи головы (`HeadSkin/EarL/EarR`), скрывает старую `Hair`, строит `HairRoot` с 5 причёсками (`Hair0_*`..`Hair4_*`), глаза/брови, бороду/усы (`_beardParts`), тактический визор со свечением (`_visorParts`), 4 комплекта одежды (`Civ0_*` Техник, `Civ1_*` Пилот, `Civ2_*` Инженер, `Civ3_*` Исследователь) на торсе и регистрирует торс/пояс/куртку/рюкзак/детали одежды в `_torsoScaleParts`.
- `ApplyProfile(profile, showNickname=false)`: копия + `Sanitize()` → `RefreshCustomizationVisual()`; при `showNickname` создаёт/обновляет `NicknameTag` (`y=2.12`) с `PlayerNicknameTag`, иначе скрывает.
- `RefreshCustomizationVisual()`: телосложение `factor` → для `_torsoScaleParts`: `localPosition.x = P.x*factor`, `localScale = (S.x*factor, S.y, S.z*factor)`; плечевые пивоты `_armL/_armR.localPosition.x = base.x*factor`; корень/ноги/коллайдеры не меняются. Цвета: кожа, волосы, рукава (`_eqJacket ? SuitSleeveColor : ClothTintColor`), ноги (`_eqPants ? SuitPantsColor : ClothPantsColor`), акценты. Видимость: причёска `!_eqHelmet && i==hairstyle`; борода `!_eqHelmet && faceStyle∈{1,3}`; визор `!_eqHelmet && faceStyle∈{2,3}`; комплект `!_eqJacket && s==outfitStyle`.
- `SetEquipment(...)` после переключения слотов вызывает `RefreshCustomizationVisual()` и скрывает ник в первом лице; `SetWorld(world)` пробрасывает мир в ник; `SetNicknameVisible(visible)`.

### `PlayerNicknameTag.cs`
- `TextMeshPro` 34 pt, `TextAlignmentOptions.Center`, цвет `(0.95,0.96,0.90)`, обводка 0.18, `sizeDelta (16, 2.4)`, `localScale 0.012`; слой 0.
- `WorldFont()`: `TMP_FontAsset.CreateFontAsset(RuntimeKit.UiFont())` (кириллица из BoldPixels), fallback — `TMP_Settings.defaultFontAsset`; `Initialize(nickname, world)`, `SetNickname`.
- `EvaluateAlpha(distance, fogDensity, stormIntensity)`: `distFactor = 1 - InverseLerp(7, 16, distance)`; `storm = max(fog ? fogDensity : 0, clamp01(stormIntensity)*0.55)`; `stormFactor = 1 - SmoothStep(InverseLerp(0.05, 0.42, storm))`; итог `distFactor*stormFactor`.
- `Refresh(cam, dt)`: `cam ?? FindFaceCamera()` (камера с `targetTexture == null` и макс. `depth`); дистанция до камеры; `transform.rotation = cam.transform.rotation` (billboard); `stormIntensity = max(World.StormIntensity, World.StormManager.StormVisual)`; `Alpha = MoveTowards(Alpha, TargetAlpha, dt*3.2)`; `Label.color.a = Alpha`, `Label.enabled = Alpha > 0.02`; `LateUpdate` вызывает `Refresh(FindFaceCamera(), Time.unscaledDeltaTime)`. Диагностика/тесты: `Alpha`, `TargetAlpha`, `LastDistance`, `LastStorm01`, статические `FacingUpdates`, `LastFacingFrame`.

### `CharacterCustomizationPanel.cs`
- `Build(canvasParent, worldParent, onClose)`: `BuildPreviewStage` + затемнение `CharacterRoot` + панель `CharacterPanel` 1640×920.
- 3D-сцена: `CharacterPreviewStage` на `y=-600`; `PreviewModelRoot`; `PlayerBody.Create(..., true, Layers.Preview)`; `SetFirstPerson(false)`; `SetEquipment(false×5)`; `ApplyProfile(CharacterProfile.Current)`; подиум + бирюзовое кольцо (слой Preview); тёплый/холодный Point-свет (range 7/6); `CharacterPreviewCamera` (`0,1.16,-3.45`, смотрит на `0,1.02,0`, FOV 34°, `cullingMask = 1<<30`, `depth=-10`, `targetTexture` — `CharacterPreviewRT` 580×740 ARGB32 AA2, `enabled=false` до открытия).
- UI: InputField ника (`characterLimit=20`, placeholder, `onValueChanged` — сохранение непустого, `onEndEdit` — пустой → случайный, `Sanitize`); ползунки `BuildSlider`, `SkinSlider`, `HairColorSlider`, `ClothColorSlider` (`UiWidgets.MakeSlider`); циклические строки `Причёска`/`Лицо / детали`/`Одежда (гражд.)` с кнопками `‹`/`›`; подписи значений `_buildValue/_skinValue/_hairColorValue/_clothColorValue`, `HairstyleValue/FaceValue/OutfitValue`, `SavedHint`; кнопки «СОХРАНИТЬ», «← НАЗАД».
- Логика: `Open()` (перезагрузка `CharacterProfile.Load().Clone()`, показ, сброс yaw, вкл. камеру, `ApplyProfile` + `SetEquipment(false…)`, `RefreshControls`), `Close()` (сохранение, скрытие, выкл. камеру, `_onClose`), `SaveProfile()`, `OnProfileEdited(refreshControls)` (автосохранение + `PreviewBody.ApplyProfile`), `CycleHairstyle/CycleFaceStyle/CycleOutfit(delta)`, `SetPreviewYaw(yaw)`; `Update`: idle `PreviewBody.AnimateLocomotion(0,0,0,true,...)`, вращение ЛКМ по `RawImage` (`PreviewYaw += delta.x*0.45`, снятие фокуса EventSystem). Публичные свойства: `IsOpen`, `Profile`, `PreviewBody`, `PreviewCamera`, `PreviewTexture`, `PreviewModelRoot`, `PreviewYaw`, `NicknameInput`, слайдеры, тексты значений.

### `PlayerRig.cs` / `MainMenuController.cs` / `GameUI.cs`
- `PlayerRig`: `PlayerNetworkState` + `profile`, `profileSynced`; `CaptureNetworkState()` → `profile = CharacterProfile.Current.Clone(), profileSynced = true`; `ApplyNetworkState(s)` при `s.profileSynced && s.profile != null` → `_body.ApplyProfile(s.profile, remoteProxy)`, `remoteProxy = World == null || World.Player != this`; `PlayerRig.ApplyProfile`; при создании тела — `SetWorld(world)` и `ApplyProfile(CharacterProfile.Current, false)`.
- `MainMenuController`: кнопка «ПЕРСОНАЖ» (`OpenCharacter`), объект `CharacterCustomization` (до `SettingsPanel`), `CharacterPanel`, `IsCharacterOpen`, `OpenSettings`/`OpenRoom` закрывают экран персонажа, Esc закрывает его первым, `CharacterProfile.Load()` при старте, footer `v0.26.0`.
- `GameUI`: в `_previewBody` после `SetEquipment(...)` вызывается `ApplyProfile(CharacterProfile.Current, false)`.

### Ассеты и сборка
- `Assets/TextMesh Pro/` — TMP Essential Resources (шейдеры `TMP_SDF*`, `TMP_Bitmap*`, `TMP_Sprite`, `Resources/TMP Settings.asset`, `LiberationSans SDF`, стили, line-breaking, OFL-лицензия).
- `Assets/Editor/TmpAssetSetup.cs`: `EnsureSettings()` — при отсутствии `Assets/TextMesh Pro/Shaders` импортирует `TMP Essential Resources.unitypackage` из пакета `com.unity.ugui`; удаляет дубликат `Assets/Resources/TMP Settings.asset`; добавляет TMP-шейдеры в `ProjectSettings/GraphicsSettings.asset` → `m_AlwaysIncludedShaders`; вызывается в `PrototypeSetup.SetupAndTest/CreateSceneMenu/BuildWindows`.
- `LunarVan.Runtime.asmdef`: + `Unity.TextMeshPro`; `LunarVan.Tests.PlayMode.asmdef`: + `Unity.TextMeshPro`.

### Тесты
- Новый `CharacterV026_MainMenuCustomization_Profile_Network_And_NicknameTag`: дефолтный профиль `Пилот_XX` + запись в PlayerPrefs; кнопка «ПЕРСОНАЖ» → `CharacterCustomizationPanel` (InputField, 4 слайдера, превью-камера/RT 580×740, `PreviewBody` без шлема/скафандра/обуви/рюкзака, причёска и гражданская одежда видны, `transform.localScale == one`); скриншот `Logs/mainmenu_character.png`; `SetPreviewYaw(35)`; ввод ника, телосложение 1.15/0.85/1.10 (торс X/Z = 0.52/0.32 × build, плечи = 0.35 × build), кожа (0.05 темнее 0.95), полный цикл 5 причёсок (HairRoot), цвет волос, 4 стиля лица (борода/визор), 4 комплекта одежды (Civ2 активен, Civ0 скрыт), цвет ткани, перезагрузка профиля из PlayerPrefs; закрытие экрана/камеры; в игре — профиль на теле, Animator, 5 слотов, полная тестовая модель: скафандр/шлем скрывают причёску/визор/одежду, без шлема появляются причёска/визор, без скафандра — гражданская одежда/причёска/визор, цвет ткани, телосложение; `AnimateLocomotion` работает; `CaptureNetworkState` (`profileSynced`, поля), удалённая модель с `ApplyProfile(net.profile, true)` → `PlayerNicknameTag` (TMP), текст, билборд к камере, альфа вблизи >0.5, на 14 м падает, при возврате растёт, в буре (`ForceStorm(10)`, `fogDensity > 0.2`) < 0.12; восстановление профиля/тумана. Итого **22/22 PlayMode**; `SetupAndTest` OK; Windows x64 — сборка успешна.

---

## 41. Пересборка карты · Шаг 1 (v0.27-dev) — Базовый рельеф Unity Terrain

### `PerlinNoise.cs` (новый)
- Детерминированный 2D-градиентный шум Перлина (16 градиентов по кругу, целочисленный хэш `HashU`, квинтическое сглаживание `Fade`), `Perlin01(x,z,seed)` → 0..1.
- `Fbm(x,z,octaves,lacunarity,gain,seed)` — многооктавный FBM (0..1); `RidgedFbm(...)` — ridged-многофрактал `(1−|2n−1|)²` (скалистые гряды).
- `TileableFbm(u,v,basePeriod,octaves,gain,seed)` — тайлящийся Перлин (заворот решётки по модулю периода, каждая октава удваивает период) для бесшовных текстур слоёв; `Hash01` — крупинки.

### `LunarTerrainBuilder.cs` (новый)
- Индексы слоёв: `LayerBase=0`, `LayerHighland=1`, `LayerLowland=2`, `LayerScarp=3`, `LayerCraterRim=4`, `LayerTrack=5`, `LayerCount=6`.
- `LayerSpecs()` — 6 спецификаций (имя, `TileSize` 9–18 м, `Smoothness` 0.05–0.12, палитра Dark/Light/Accent, `AccentChance`, `Cracks`, `WarmPatches`): `RegolithBase`, `HighlandDust`, `LowlandMaria`, `ScarpBasalt`, `CraterEjecta`, `CompactedTrack`.
- `MakeTexture(...)` — текстура 256×256 RGB24 (мип-уровни, Repeat, Trilinear, aniso 4): `n1=TileableFbm(4,4 окт)`, `n2=(12,3)`, `n3=(40,2)`, градиент Dark→Light, тёмные микровпадины/светлые пятна, трещины по изолинии `|n2−0.5|` и ржавые прожилки для `ScarpBasalt`, редкие акцентные крупинки (бирюза/лёд/белый) и тёмные поры.
- `CreateLayers(seed,tint)` (рантайм) / `CreateLayersAssets(terrainDir,seed,tint)` (Editor: сохраняет текстуры `Textures/LunarTex_*.asset` и слои `Layers/Lunar_*.terrainlayer`, `AssetDatabase.CreateAsset`).
- `TerrainTemplate()` — общий материал `Shader.Find("Universal Render Pipeline/Terrain/Lit")` (fallback `Nature/Terrain/Standard`), назначается в `Terrain.materialTemplate` (без него созданный скриптом Terrain рисуется розовым).
- `CreateTile(name,parent,origin,tileSize,heightRange,heightRes,alphaRes,normHeights,alphamaps,set,out td)` (рантайм): GameObject слоя `Terrain`, `Static`; `TerrainData.heightmapResolution=heightRes`, `size=(tileSize,heightRange,tileSize)`, `terrainLayers=set.Layers`, `alphamapResolution=alphaRes`, `SetHeights`, `SetAlphamaps`, `SetBaseMapDirty`; `Terrain` (`materialTemplate=TerrainTemplate()`, `heightmapPixelError=5`, `basemapDistance=1600`, `drawTreesAndFoliage=false`, `shadowCastingMode=On`, `allowAutoConnect=true`); `TerrainCollider.terrainData=td`.
- `CreateTileAsset(...)` (Editor): `AssetDatabase.CreateAsset(td, path)` **до** `SetHeights/SetAlphamaps` (иначе альфамапы не сериализуются и остаются дефолтными base=1.0), затем `SetBaseMapDirty`, `EditorUtility.SetDirty`.
- `DestroyLayers(set)` / `LayerSet { Layers, Textures }`.

### `PlanetTerrain.cs` (переработан рельеф)
- Константы карты: `TerrainXMin=−1000`, `TerrainZMin=−500`, `TerrainSizeX=2000`, `TerrainSizeZ=8000`, `TerrainTileSize=1000`, `TerrainTilesX=2`, `TerrainTilesZ=8`, `TerrainHeightmapRes=513`, `TerrainAlphamapRes=256`, `TerrainBaseY=−110`, `TerrainHeightRange=260`, `TerrainResourcePath="Prototype/Terrain"`, `RouteLayoutSeed=1969` (планировка трассы фиксирована для совпадения с запечённым Terrain), `RoadShoulder=10` (зона влияния дороги 14,5 м).
- Публичные: `TerrainTileCount`, `Terrains`, `TerrainDatas`, `TerrainLayers`, `TerrainRoot`, `SampleTerrainHeight(x,z)`, `CraterRimWeight(x,z)`, `AnalyticSurfaceHeight(x,z)`; сохранены `BaseHeight`, `SurfaceHeight`, `Refresh/UpdateStreaming/ProcessQueue/SetQuality` (совместимость), `Destroy`.
- `RawRelief(x,z)`: доменное искажение (Перлин 3 окт., ±105 м) + `Fbm` 6 окт. (`0.00112`, ±36 м) + `Fbm` 5 окт. (`0.0039`, ±13 м) + `RidgedFbm` 4 окт. (`0.0066`, ±16 м) + `Fbm` 3 окт. (`0.031`, ±2,4 м).
- `BaseHeight(x,z)`: `RawRelief` → террасы в каменистых зонах (`terraceMask=Smooth(0.46,0.72,Fbm(...))`, шаг 6 м, `Smooth(0.28,0.72,f)`, смешивание 0,78) → кратеры по сетке-ускорителю (`CraterCell=128`: `bowl=1−Smooth(0.10,1,t)`, `rim=exp(−((t−0.97)/0.17)²)` ×0,46·Depth, выбросы 0,18·Depth до 1,62R, центральная горка 0,48·Depth при R>30, t<0,36) → плато (ровная вершина 60% радиуса, уступ до R, лёгкая фактура 6%) → каньоны (отсев по габаритам, `w=1−Smooth(0.48H,H,d)`, плоское дно) → гребни → горный бортик по краям карты (0–160 м, +48…+82 м).
- `GenerateTerrainFeatures`: 14 плато вдоль трассы + 12 процедурных плато по всей карте вне трассы (радиус 95–165 м, `Top=RawRelief(center)+10…19`); каньоны вдоль трассы +35% глубины (`AddCanyonAlong`), поперечный 27 м, разломы под мостами 48/57 м; 11 гребней.
- `GenerateCraters`: 28 героев у трассы + 58 случайных у трассы (глубина 0,18–0,30 R) + ~95 по всей карте (R 10–64 м, глубина 0,20–0,34 R, без пересечений с трассой/друг другом) → `BuildCraterGrid()` (сетка 128 м, зона 1,62R).
- `BuildUnityTerrain`: проход 1 — мировые высоты 16 тайлов по `AnalyticSurfaceHeight` (кламп `TerrainBaseY+1.5 .. +Range−1.5`), `EstimateHeightRange()` (перцентили 14%/80% → `_lowH/_highH`); проход 2 — нормированные высоты, `BuildTileAlphamaps`, редакторский `CreateTileAsset` либо рантайм `CreateTile`; `SetNeighbors(left, top, right, bottom)`; `_terrainReady=true`.
- `BuildTileAlphamaps(tile, baseX, baseZ)`: для каждого текселя 3,9 м — высота и уклон по `SampleTerrainHeight` (±eps), `e01=(h−lowH)/(highH−lowH)`, `low=1−Smooth(0.06,0.40,e01)`, `high=Smooth(0.58,0.92,e01)` (+ маска плато 0,92), `steep=Smooth(0.50,1.05,slope)`, `rim=CraterRimWeight·(0.78+0.22·Fbm)`, `track` вдоль трассы (`1−Smooth(3.2,RoadDustFade,dist)` × patchность 0,45+0,80·Fbm × 0,85; на пролётах мостов 0). Приоритетное смешивание: track → rim(0,88) → scarp(0,94) → low(0,90) → high(0,90) → base (сумма = 1).
- `TryBuildTerrainFromAssets()`: `Resources.Load<TerrainData>("Prototype/Terrain/Tiles/TerrainTile_{cx}_{cz}")` для 16 тайлов; создаёт GO `TerrainTile_cx_cz` (Static, слой Terrain) с `Terrain` (`materialTemplate=TerrainTemplate()`) и `TerrainCollider`, сшивает соседей, кэширует высоты из `td.GetHeights` в `_tileHeights` (мировые метры), `_ownsTerrainAssets=false` (ассеты не уничтожаются), `_terrainReady=true`. Загрузка ~0,05–0,2 с.
- Если ассетов нет — рантайм-фолбэк `BuildUnityTerrain()` (~55–90 с в редакторе); `Destroy()` освобождает только собственные рантайм-ассеты; `PlanetTerrain.BakeTerrainToAssets(dir,seed,tint)` (#if UNITY_EDITOR) запекает 16 `TerrainData` + слои + текстуры.
- `SurfaceHeight(x,z)`: после сборки — билинейная выборка `SampleTerrainHeight` из сетки высот тайла (совпадает с `TerrainCollider`, расхождение с `Terrain.SampleHeight` ≤0,08 м), до сборки — `AnalyticSurfaceHeight`. `AnalyticSurfaceHeight`: `BaseHeight` + старт (Smooth 16–42 м от `RoutePoints[0]`, широкая ровная площадка у фургона/трапа) + финиш (20–52 м) + полка дороги (`RoadHalfWidth=4.5`, `RoadShoulder=10`, вне пролётов мостов) + площадки лут-зон.
- Удалены чанковые меши/`MeshCollider`/`BuildChunkAlbedo`; сохранены `BlendAlphamap`, `RegolithColor`, `SignedLateral`, `ApplyRegolithTexture` (фон меню/совместимость) и маршрут/биомы/мосты/лут-зоны/`SidePois`/`IsBridgeAt`.

### `LunarTerrainAssetSetup.cs` (Editor, новый) + `PrototypeSetup.cs`
- `TerrainDir="Assets/Resources/Prototype/Terrain"`, `Tiles/`, `Layers/`, `Textures/`; `HasAllAssets()` проверяет все 16 `TerrainData` (резолюция 513, 6 слоёв); `EnsureAssets()` (быстрый выход, если запечено; иначе `PlanetTerrain.BakeTerrainToAssets(TerrainDir,1969,Color.white)`); `ForceBake()` — пункт меню «Lunar Van → Пересобрать ассеты Terrain (Шаг 1)».
- `PrototypeSetup`: `EnsureAssets()` вызывается в `SetupAndTest`, `CreateSceneMenu`, `BuildWindows`; `RunSelfTest` проверяет 16 `Terrain` + 16 `TerrainCollider` + 6 слоёв + отсутствие старых чанков + ровность полки (0,004 м).
- `WorldBootstrap.BuildExpedition`: передаёт `tint` в `new PlanetTerrain(..., routeLength, tint)`.

### `PlayerRig.cs` (фикс входа в фургон на неровном рельефе)
- В начале `UpdateOnFoot` добавлена проверка doorway-зоны (`vlp.z 0.34..1.66`, `vlp.x 0.45..1.60`, `vlp.y 0.68..1.55`) при `Van.DoorOpenForEntry` → `EnterVan()` до `TrySnapToGround`; иначе на склонах/уступах нового рельефа игрока притягивало к земле и шаг в салон не срабатывал.

### Тесты
- Обновлены 3 места старых тестов под Terrain: `PrototypeScene` — `TerrainCollider` (16) вместо `MeshCollider` чанков; `GraphicsQuality` — `Terrain` + `TerrainCollider` + Static + отсутствие `Chunk_` MeshCollider; `WorldV014` — проверка альфамап/слоёв `TerrainData` вместо `Chunk_*_L0` `MeshRenderer`.
- Новый `TerrainV027_Step1_UnityTerrain_Relief_Colors_Colliders_NoRoadMeshes`: 16 тайлов 1000×1000 м (2000×8000 м), `heightmapResolution=513`, `TerrainCollider` на слое Terrain, Static, нет `MeshCollider`/`Chunk_*`/`Road`/`RoadDash`; 6 слоёв с текстурами Repeat, контраст яркости (low 0,12 < base 0,45; scarp 0,17; high 0,77; rim 0,77; track 0,28), все слои покрывают альфамапы (сумма весов 1); рельеф: перепад 110 м, std 15 м, крутые склоны 6,9%, ровные полки 32%; 181 кратер, у 21/24 проверенных чаша+вал (лучший вал 6,9 м, чаша 16,9 м), герой-кратер у старта (чаша 4,9 м); 26 плато (9/10 ровные и приподнятые), 10 каньонов (каньон −29 м при дороге −9,7 м, разломы под мостами >25 м), 11 гребней; `SurfaceHeight` vs `Terrain.SampleHeight` ≤0,08 м, 12 лучей в `TerrainCollider`; скриншоты `Logs/terrain_v027_{start_overview,crater,canyon,plateau,wide}.png`. Итого **23/23 PlayMode**, `SetupAndTest` OK.

---

## 42. Пересборка карты · Шаги 2–3 (v0.28–v0.29-dev) — маршрут, дорога без Z-fighting, мосты, ориентиры, периметр, туман, свет, Bloom и 3D-объекты

### `PlanetTerrain.cs` (маршрут, выравнивание, колея, мосты, периметр)
- **Адаптивный профиль маршрута** (`ComputeRouteHeights`, `RouteMaxGrade = 0.10`): `raw[i] = BaseHeight` вдоль оси; разломы под мостами (±8 м) и поперечный каньон (s≈890 ±30 м) заполняются линейной вставкой между берегами; box-фильтр ×2 радиусом 16 точек (64 м); длинные волны подъёмов `2,6·sin(s·0,0042+0,6)+1,4·sin(s·0,0093+2,1)`; 5 итераций ограничения уклона 10% (вперёд/назад); финальный box-фильтр радиусом 3. Диагностика: `MaxRouteCutFill`, `MeanRouteCutFill` (~2,27 м), лог `Route profile (step 2)`. `ProfileHeight/ProfileS/ProfileY` оставлены для совместимости.
- **Коридор дороги:** `RoadShelfHalfWidth = 9` (плоская полка 18 м), `RoadShoulderWidth = 14` (откосы 14 м, 2,3× к прежним 6 м), `SafePadHalfWidth = 14` (площадки у чекпоинтов/почтоматов), `SafePadCore = 8`, `SafePadFade = 18`; `CheckpointPadFactor(s)` — те же 9 чекпоинтов, что в `WorldBootstrap.BuildCheckpoints`.
- `WildSurfaceHeight(x,z)`: `BaseHeight` (Perlin/кратеры/каньоны/плато/гребни + новые горные хребты периметра) + стартовая (16–42 м) и финишная (20–52 м) площадки + площадки `SidePois`.
- `TryRoadFlatten(x,z,out roadY,out weight, float wildHeight = NaN)`: `NearestRouteFast(x,z, 28)`, `half = Lerp(9, 14, pad)`, `w = 1 − Smooth(half, half + 14, dist)`. Внутри `IsBridgeAt(s)`: `depth = roadY − wildHeight`; если `depth > 0`, `w *= 1 − Smooth(2.5, 6, depth)` (глубже 6 м — не выравниваем: под мостом пропасть; берега/подходы выравниваются под настил, земля не вылезает над ним). `AnalyzeSurfaceHeight` = `WildSurfaceHeight` + `TryRoadFlatten(..., h)`.
- `ApplyRoadCorridorPass()` (шаг 2): по всем 16 тайлам (513×513 узлов) вызывает `TryRoadFlatten(x,z,out roadY,out w, hs[j,i])` и плавно пишет `hs[j,i] = Clamp(Lerp(wild, roadY, w))`; результат сохраняется в `TerrainData.SetHeights` (нормированные высоты) в `CreateTileAsset` (Editor) / `CreateTile` (рантайм-фолбэк). Лог `Road corridor pass: N heightmap nodes ...`.
- **Горные хребты периметра** в `BaseHeight` (заменяют старый бортик): полоса `rimBand = 210 м` от края; `band = 1 − Smooth(100, 210, edge)`; `r1 = RidgedFbm(…0.0052, 4 окт.)`, `r2 = RidgedFbm(…0.0125, 3 окт.)`, `n3 = Fbm(…0.0031, 3 окт.)`; `wall = 130 + 90·r1 + 40·r2 + 30·n3`; `front = band^1.35`; `crest = Smooth(0, 80, 80 − edge)`; `h += front·wall·(0.70 + 0.30·crest)`; террасы-ярусы 26 м (`h = Lerp(h, max(h, stepped), band·0.30)`).
- **Диапазон высот:** `TerrainBaseY = −150`, `TerrainHeightRange = 525` (до +375 м). `EstimateHeightRange` исключает узлы ближе 240 м к краю (пороги покраски по внутреннему рельефу).
- **Колея (`BuildTileAlphamaps`):** `TerrainAlphamapRes = 512` (~1,95 м/тексель). `w = (1 − Smooth(2.5, RoadDustFade=13, dist))^1.25`; `rutBand = exp(−((lat−1.6)/2.4)²)`, `crown = 0.80 + 0.20·rutBand`; `patch = Fbm(x·0.027, z·0.027, 3 окт.)`; `track = w·clamp01(0.38 + patch·0.80)·crown·0.72`; `drift = Fbm(x·0.019, z·0.019, 3 окт.)`; `dust = w·Smooth(0.42, 0.74, drift)·0.45` (добавляется в вес `HighlandDust` поверх колеи). На `IsBridgeAt` колея = 0. Приоритеты слоёв: track → rim(0,88) → scarp(0,94) → low(0,90) → high(`clamp01(high·0.90 + dust)·0.90`) → base.
- **Мосты (`BuildBridges`):** `BridgeDeckWidth = 8.8`, `BridgeColliderWidth = 9.0`, `BridgeRailX = 4.45`; 4 моста × 6 сегментов; `BoxCollider.size = (9.0, 0.5, len + 1.2)` с перекрытием 0,6 м (без щелей на изгибах/стыках), центр `(0, −0.25, 0)` — верх на высоте настила; `Deck` 8,8×0,16×len, `DeckEdge` (стёртая жёлтая кромка в пределах коллайдера), `TrussBeam/TrussLow/Rail/Post/Brace` на `±4,45 м` (слой Prop, без коллайдеров), `BridgeLamp` на въезде/выезде.
- **Публичные помощники для шага 3:** `IsNearRoute(x,z,maxDist)` (по сетке-ускорителю), `CraterSites()` (`CraterSite { Center, Radius, Depth }`), `CanyonSites()` (`CanyonSite { Pts, HalfWidth, Depth }`), `RoadShelfHalfWidth/RoadShoulderWidth/SafePadHalfWidth`, `TerrainAlphamapRes`.

### `WorldBootstrap.Dressing.cs` (partial-класс, шаг 3)
- `WorldBootstrap` объявлен `partial`; `BuildExpedition` вызывает `BuildWorldDressing()` после `BuildBiomeEnvironment()`. Публичная статистика: `DressObjectCount` (787), `DressRockCount` (278), `DressTreeCount` (74), `DressCrystalCount` (94), `DressBushCount` (201), `DressIndustrialCount` (99 = 38 опор + 10 труб + 51 маячок), `DressDebrisCount` (41), `DressLightCount` (17).
- `DressInitMaterials()` — 22 общих `RuntimeKit.Lit` материала (все `enableInstancing = true`): `DressRockDark/Mid/Warm/Pale`, `DressTrunk`, `DressLeafCyan/Violet/Pink` (Emission), `DressGlowCyan/Violet` (яркие для Bloom), `DressBushTeal/Violet`, `DressRust/RustDark/Metal/Concrete/Hazard`, `DressLampAmber` (Emission (2,0; 0,95; 0,25)), кристаллы — общие ключи `CrystalCyan/Violet/Magenta/Amber`.
- `DressSpotOk(x,z,minRoute,maxSlope,minSpacing,nearPoiAllowed)`: внутри карты с отступом 230 м от края (вне гор периметра); `!Planet.IsNearRoute(x,z,minRoute)` (проезд свободен); не на площадках `SidePois` (кроме обломков); уклон по `SurfaceHeight` ±2,2 м ≤ `maxSlope`; дистанция до уже поставленных объектов ≥ `minSpacing`.
- `DressCorridor(L)`: скалы 95 (латераль 29–112 м), деревья 62 (32–116 м), кристаллы 48 (29–108 м), кусты 115 (27–88 м) по сторонам трассы. `DressCraters()`: у кратеров R≥13 на кольце 1,04–1,32R — скалы до 200, кристаллы до 74, кусты до 170. `DressCanyons()`: по бровкам каньонов (HalfWidth + 2,5–9,5 м) — до 255 скал и 192 кустов. `DressFarField()`: дальняя карта — +48 скал, +20 кристаллов, +12 деревьев, +22 куста. `DressIndustrialRoute(L)`: янтарные маячки каждые 128 м на 25,8–28,8 м от оси (каждый 3-й с тёплым Point Light `WarmBeaconLight`: цвет (1; 0,62; 0,28), интенсивность 1,15, range 9), ржавые опоры каждые 176 м на 32–48 м, трубы рядом с каждой второй опорой. `DressSideDebris()`: по 3 обломка вокруг каждой из 14 лут-зон (10,5–16,5 м от центра).
- Фабрики: `DressRock` (варианты: шпиль / группа валунов / кластер клинков; сфера-коллайдер при size ≥ 1,25), `DressTree` (ствол-цилиндр, ветвь, 2 светящиеся кроны, 2 «фонарика»; капсульный коллайдер ствола; имя `Flora_Tree_N`), `DressCrystal` (холм + Core + 2–4 шарда; сфера-коллайдер; редкий `CrystalLightMinor` у крупных), `DressBush` (2 кома + 2 бутона; без коллайдеров; `Flora_Bush_N`), `DressSupport` (PostL/PostR/Beam/Brace/BaseL/BaseR/Pipe/Hazard/Lamp; BoxCollider), `DressPipeRun` (PipeA/PipeB/SaddleA/SaddleB/Flange/Lamp; BoxCollider), `DressBeacon` (Base/Post/Hazard/Head/Cap/Lamp; `WarmBeaconLight` опционально; BoxCollider), `DressDebris` (Plate/Tank/Crate/PipeBit/Hazard; BoxCollider). У каждого объекта: `AddDecorTag(root, kind, distanceScale, densityRank, detailNames)`, `AddLodGroup(root, height, основные рендереры)` (≥2 уровня LOD), простые коллайдеры (никогда `MeshCollider`).

### `HorizonHaze.cs` + `Resources/Shaders/HorizonHaze.shader`
- Шейдер `LunarVan/HorizonHaze` (URP Core.hlsl, `Blend SrcAlpha OneMinusSrcAlpha`, `ZWrite Off`, `ZTest LEqual`, `Cull Off`, очередь `Transparent+20`): `t = saturate(normalize(positionOS).y)`, `k = 1 − smoothstep(_FadeStart, _FadeEnd, t)`, `alpha = _HorizonAlpha·k²` (цвет `_Color`). Игнорирует туман; рисуется только по небу (depth test отсекает пиксели ближе сферы).
- `HorizonHaze` (компонент на сфере `HorizonHaze`, radius 6200, scale 12400): в `LateUpdate` следует за `PlayerNicknameTag.FindFaceCamera()`, берёт цвет `RenderSettings.fogColor`, гасит альфу при плотности тумана >0,02…0,10 (в бурю небесная дымка гаснет). Создаётся в `WorldBootstrap.BuildSky` (`BuildHorizonHaze()`), шейдер добавлен в Always Included Shaders (`TmpAssetSetup.EnsureAlwaysIncludedShaders`).

### `WorldBootstrap.BuildSky` / `LunarStormManager` / `EnvironmentQuality`
- **Спокойный туман:** `LunarStormManager.CalmFogDensity = 0.0056` (Exp2-видимость `sqrt(3)/density ≈ 309 м`), `CalmFogColor = (0.24, 0.27, 0.42)`, `CalmFogVisibilityMeters = 309`. `BuildSky` включает `RenderSettings.fog = true`, `ExponentialSquared`, задаёт цвет/плотность, вызывает `BuildHorizonHaze()`.
- `EnvironmentQuality.UpdateStormFx`: туман всегда включён; `fogDensity = Lerp(0.0056, _profile.StormFogDensity=0.58, visual01)`; `fogColor = Lerp(CalmFogColor, StormFogColor, Smooth(0,1,visual01)) + flash·(0.06,0.08,0.11)`; на пике — 0.58 (≈3 м). `StormVisibilityNow` в спокойную погоду ≈309 м.
- **Свет:** `BuildSky`: `sunDir = (0.80, 0.16, 0.56).normalized` (высота 9,3°), `sun.color = (1; 0,64; 0,40)`, `intensity = 2.05`, `LightShadows.Soft`, `shadowStrength = 0.90`; `fill` (Earthshine) — `color (0.42, 0.40, 0.85)`, `intensity = 0.06` (плоский залив убран); `_baseAmbientColor = (0.10, 0.11, 0.20)`. Поля `_baseSunColor/_baseSunIntensity/_baseFillIntensity/_baseAmbientColor` обновлены; бурю/восстановление см. `LunarStormManager`.
- **Bloom:** `High.BloomIntensity = 0.38`, `Ultra.BloomIntensity = 0.55`; `EnsurePostFx`: `threshold = 0.85`, `scatter = 0.62` (лёгкое свечение кристаллов, фар, маячков и биолюминесцентных крон), Vignette/FilmGrain без изменений (на Low/Medium постобработка по-прежнему выключена).
- `EnvironmentQuality` регистрирует новый свет `WarmBeaconLight` как второстепенный (`Importance = 1`: на Medium выключен, на High/Ultra включён).

### `WorldBootstrap.cs` (точечные изменения шага 2–3)
- `BuildFantasyProps` (кристальные поля): пропуск стоянок `NearCheckpointArc(s, 15f)`; выбор латерали из ровных кандидатов `{20, 23, 16, 8.3, 7.6}` по уклону `SurfaceHeight` ≤ 0,25 (на склонах/у каньонов поле ставится на плоскую полку у дороги, чтобы жила была доступна для добычи).
- `BuildRoadsideBeacons` (шаг 2): шаг 70 м без пропусков; у чекпоинтов ориентир сдвигается на 8,8 м от оси; вешки/маячки слегка углублены, у каждого пыльный сугроб.

### Тесты (итого 25/25 PlayMode)
- `RouteV028_Step2_RoadFlattening_AlphamapTrack_Bridges_And_Guides`: маршрут (8000 м, извилистость 1,17, поворот 35,4 рад, 33 смены подъёма/спуска); полка 18 м (4324 замера, макс. отклонение 0,053 м), `TerrainData.GetInterpolatedHeight` ≤0,013 м, откосы 14 м без бортиков, площадки 14 м (0,011 м), чекпоинты/почтоматы на площадках; колея в альфамапе 512 (средний вес 0,52, профиль по ширине 0,50/0,51/0,49/0,30/0,13/0,00, пыль 51 тексель, на мостах 0); 4 моста × 6 сегментов, `BoxCollider` 9,0 м, настил 8,8 м, запас 1,8 м/сторона к габариту фургона 5,4 м (с зеркалами), 36 лучей в настил, под мостом >25 м; 114 ориентиров (76 вешек, 38 мигающих маячков, 19 огней), шаг 70,0 м, латераль 4,2–8,8 м.
- `MapV029_Step3_PerimeterMountains_CalmFog_Lighting_Bloom_And_Dressing`: периметр (кромка средн. 211,7 м, мин. 176,7 м, макс. 243,6 м; внутри средн. 2,6 м / макс. 28,6 м; предгорья 16,5 → середина 81,8 → кромка 211,7 м); туман (fog=true, Exp2, 309 м, цвет 0,24/0,27/0,42); свет (солнце 9,3°, тёплое, 2,05, Soft, сила 0,90; fill 0,06; ambient 0,10/0,11/0,20; Bloom 0,38, threshold 0,85); дорога (18 м + 14 м, альфамапа 512, профиль колеи 0,61→0,00, макс. шаг 3,29 м/0,5 м, нет меша Road); декор (787 объектов, 278/74/94/201/99/41, 22 общих материала, все instanced, 787 `DecorTag` и 787 `LODGroup`, 0 `MeshCollider`, 1324 emission-рендерера, 11 emission-материалов, 17 тёплых Point Light, все объекты вне ±24 м от оси, обломки 7–22 м от центров POI, стоят на поверхности); сохранность броневика/игрока/9 чекпоинтов/9 почтоматов/жил; скриншоты `Logs/map_v029_*.png`.
- Обновлены: `StormV015` (спокойный туман теперь включён: Exp2, видимость 250–350 м, холодный оттенок), `Inventory` (порог движения кисти руля 0,05 м вместо 0,08 м), `TerrainV027` (глубина поперечного каньона >7 м относительно адаптивной высоты дороги), `TerrainV027`/`RouteV028` проверки под новые ширины/альфамапу.

---

## 43. Наполнение мира · Шаг 3 (v0.30-dev) — биом-зоны, плавные переходы, дальние лендмарки, боковые точки лута и кристальные жилы

### `WorldBootstrap.cs` — биом-зоны и плавное перетекание пейзажа
- **Секции:** `PlanetTerrain.SectionLength = 1000` м, 8 секций на маршруте ~8 км; порядок биомов `CrystalForest → IndustrialCanyon → RiftBridges → GeyserPlateau` ×2 (`BiomeTypeAt(s)`); на 18 м/с секция проходится за 55,6 с. Цвет/акцент на границах смешиваются 50/50 (`BiomeTintAt`).
- **`BiomeSceneryAllowed(float s, BiomeType type, ref uint st)`:** если `BiomeTypeAt(s) == type` — `true`; иначе проверяется пограничная полоса `fringe = 75` м у границы с секцией этого типа: `edgeDist = min(local, 1000 − local)`, `chance = 0.55·(1 − SmoothStep(0, 1, edgeDist / 75))`, решение детерминированное (`LunarMath.Next01(ref st) < chance`). Функция вызывается во всех циклах `BuildBiomeEnvironment` (лес: деревья/грибы/кораллы; индустрия: эстакады/трубы/вышки/контейнеры/маяки; разломы: кристаллы; плато: гейзеры/парящие камни) и для `BigCrystal` (два биома — `inGp || inCf`). Это даёт плавное «перетекание» декора (в мире 7 объектов в чужих секциях у границ) без перегруза.
- **Наполнение (факт):** 318 объектов биомного декора: 57 деревьев, 30 грибов, 22 коралла, 10 эстакад (у каждой на опоре — `WarningLamp` с `PulseGlow` и тёплый `BeaconLight` 1,15/10 м), 18 трубопроводов, 9 вышек, 20 контейнеров, 15 маяков, 22 кристалла разломов, 8 предупреждающих огней у мостов, 20 пятен свечения на дне разломов, 26 гейзеров, 33 парящих камня, 28 крупных кристаллов.
- **Чистота проезда:** латерали подняты за полку дороги: кораллы 10–22 м, маяки 10–14 м, грибы 11–24 м, контейнеры 11–18 м; `RiftPylon_{b}_{L/R}` у въездов на мосты перенесены с 4,6 на **8,4 м** от оси (край плоской полки). Минимальная латераль биомного декора — 8,4 м; коллайдеры только примитивные. Парящие камни: `FloatBob` + высота > 1,2 м над грунтом.

### `WorldBootstrap.cs` — дальние лендмарки на границах биомов
- Для каждого перехода `b = 1..7` (s = b·1000 ± 36 м; у мостов сторона меняется) выбирается ровное место из кандидатов `{62, 74, 52, 40, 28}` м от колеи: уклон по градиенту `SurfaceHeight` ≤ 0,95, расстояние до `SidePois` ≥ 18 м; иначе запасные 23 м. Фактически все 7 лендмарков стоят на **62 м**, в пределах видимости с дороги и не на лут-зонах.
- Типы (`b % 3`): `Landmark_GiantTree` (ствол 16–19 м, капсула-коллайдер, два источника света), `Landmark_TiltedTower` (вышка 16 м, крен ~17°, маяк, бокс-коллайдер), `Landmark_StoneArch` (масштаб 1,3, масштаб свода, две капсулы-коллайдера). Для арки `frame.rotation = LookRotation(−right·side, up)` — проём и руна обращены к дороге. У всех `DecorTag(Detail)`, `LODGroup` с дальностью 16 м и `CrystalLight/BeaconLight`.
- Чекпоинты на границах (9 шт.) освещены, у каждого почтомат в пределах 14 м на ровной площадке (`CheckpointPadFactor`).

### `WorldBootstrap.cs` — боковые точки лута, гроты и ресурсы
- `PlanetTerrain.GenerateSidePois()` (без изменений в v0.30): 14 зон, база `s = 650 + i·540`, сдвиг +170 у чекпоинтов (`DistToCheckpointS < 130`) и +110 у мостов (`NearBridgeCenter < 95`), латераль выбирается из `{88, 72, 106, 122}` по ровности; итог 72–122 м от колеи, интервалы 370–710 м, 4 типа (`i % 4`).
- **Кристальный грот (`Kind == 2`) — добываемая жила:** `Mound` и `Core` сохраняются в переменных, 7 шардов `GrottoShard` собираются в `List<Transform>` и кладутся в `_pendingGrottos` (`PendingGrotto { Frame, Core, Rock, Shards }`); после `BuildBiomeEnvironment()` (когда обычные поля и кластеры уже зарегистрированы) `AttachPendingGrottos()` вызывает `AttachVein(..., 120f)`. Гроты становятся `CrystalVein` (120 прочности, центральный кристалл, основание, сегменты) с индексами 145–147 в `CrystalVeins`/сети, не сдвигая индексы 0–144 (на них опираются тесты добычи/сети). Всего жил в мире — 148.
- **Кристальные поля у трассы (`BuildFantasyProps`):** кандидаты латерали `{20, 23, 16, 10.8, 10.0}`, запасной вариант 10,4 м (уклон ≤ 0,25, пропуск стоянок 15 м) — жилы не перекрывают полку и доступны для добычи.
- **Ресурсы вдоль колеи:** 399 базовых предметов (163 кристалла), 38 на кромке (≤2,6 м), все в пределах 15 м от оси, ≥10 предметов в каждой биом-секции; боковой лут — 56 предметов в 14 зонах.

### Тесты (итого 26/26 PlayMode)
- **`WorldV030_Step3_BiomeZones_Scenery_Landmarks_SidePOIs_And_CrystalVeins`:** 8 секций по 1000 м и порядок CF/IC/RB/GP ×2; 55,6 с на секцию при 18 м/с; плавность оттенка на 7 границах (<0,05); наполнение каждого биома по секциям (деревья/грибы/кораллы; эстакады/трубы/вышки/контейнеры/маяки; кристаллы/огни/свечение; гейзеры/парящие камни/крупные кристаллы); объекты соседних биомов только в полосе 85 м от границы (7 шт.); `FloatBob` и высота парящих камней; минимальная латераль ≥7 м (факт 8,4 м); 7 лендмарков (3/2/2) на 62 м, ±36 м от границ, все с LODGroup/светом/примитивными коллайдерами; 9 освещённых чекпоинтов и 9 почтоматов на ровных площадках; 14 POI в 50–150 м, 4 типа, 56 предметов лута, 3 грота-жилы с проверкой добычи `ApplyHit`, 148 жил; 399/163/38 ресурсов вдоль колеи и ≥10 на секцию; 5 скриншотов в `Logs/step3_v030_*.png`.
- Все прежние 25 тестов PlayMode (включая `TerrainV027`, `RouteV028`, `MapV029`) проходят без изменений кода рельефа/дороги/мостов.

---

## 44. Оптимизация под слабые ПК · Шаг 4 (v0.31-dev) — GPU Instancing, LODGroup, Static, Occlusion Culling и пресеты графики

### `WorldBootstrap.Optimization.cs` (partial-класс, шаг 4)
- Проход `BuildWorldOptimizations()` вызывается в `BuildExpedition` после `BuildWorldDressing()` (до `WorldQualityManager.OnWorldRebuilt`). Публичная статистика: `OptMaterialCount`, `OptInstancedMaterialCount`, `OptInstancingEnabled`, `OptAddedLodGroups`, `OptLodGroupCount`, `OptStaticTransformCount`, `OptMeshCollidersReplaced`, `OptOcclusionAreas`.
- **GPU Instancing:** обход `_worldRoot.GetComponentsInChildren<Renderer>(true)` (исключая `Terrain`, `ParticleSystemRenderer`, `TrailRenderer`, `LineRenderer`), для каждого `sharedMaterial` выставляется `enableInstancing = true`; собирается `HashSet<Material>`. Факт: 13 715 рендереров, 14 010 слотов, 1 132 уникальных материала — все инстансируемые, 0 неинстансируемых. `CrystalVein.AddPart` также ставит `inst.enableInstancing = true` для копий материалов жил.
- **LODGroup:** для каждого `Transform` мира без `LODGroup` (и без вложенного `LODGroup`), у которого ≥2 `MeshRenderer`, если это `DecorTag` или крупная неподвижная корневая конструкция (`t.parent == _worldRoot && IsImmovableForOptimization(t)`), вызывается `AddLodGroup(t, bounds.size.y)`. Факт: 1 748 LODGroup (+746), 1 735/1 735 многочастного декора.
- `AddLodGroup` в `WorldBootstrap.cs` фильтрует `ParticleSystemRenderer`/`TrailRenderer`/`LineRenderer` из полного и упрощённого наборов: LODGroup переключает только геометрию. Уровни: `LOD0 = 0.20`, `LOD1 = 0.025`, `fadeMode = None`; грань отсечения — ниже 0,025 экранной доли.
- **Static:** `IsImmovableForOptimization(t)` исключает `FloatBob` (весь `BobRoot`), `ParticleSystem`, динамические части `CrystalVein` (корень жилы остаётся Static), `Rigidbody`, группы `Pickup_*` (WorldPickup — не компонент, а запись), `Mailbox_*`, `CrystalDrill`. Остальные объекты получают `isStatic = true`, динамические — `false`. `RuntimeKit.MarkStaticTree` дополнительно не ставит Static поддереву `FloatBob`. Факт: 13 034 статичных трансформа; `FloatingStone_1/BobRoot` не Static, корень — Static; `CrystalVein.CorePart` не Static, корень — Static.
- **Occlusion:** создаётся дочерний `WorldOcclusionArea` с `OcclusionArea { center = центр Terrain, size = (2000, 525, 8000) }`; `PlayerRig` (`PlayerCamera`), `VanRig` (`CockpitCamera`, `MirrorCamera0..3`) включают `useOcclusionCulling = true` (радар/превью — по-прежнему без). Рантайм-окклюзия декора (`WorldQualityManager.EvaluateDecor`) делает `Physics.Linecast` от глаз игрока к центру `DecorTag` по слою `Terrain` и скрывает перекрытые рендереры (на серпантине s=560 — 32 скрытых объекта на «Высоком»).
- **Коллайдеры:** `RuntimeKit.ReplaceMeshCollidersWithPrimitives(_worldRoot.gameObject)` заменяет оставшиеся `MeshCollider` на Box/Sphere/Capsule по локальным габаритам; в мире 0 `MeshCollider`, 1 191 примитив, 16 `TerrainCollider`. Замена по габаритам ранее уже выполнялась для всего декора, поэтому в шаге 4 `OptMeshCollidersReplaced = 0`.

### `EnvironmentQuality.cs` — расширенные профили пресетов
Добавлены поля `EnvQualityProfile`: `MaxLODLevel`, `DetailObjectDistance`, `DetailObjectDensity`, `TreeDistance`, `TreeBillboardDistance`, `HazeStrength`, `VolumetricFog`.
- **Low:** `SmallDecorDistance=34`, `LargeDecorDistance=95`, `DecorDensity=0.30`, `LodBias=0.55`, `MaxLODLevel=1`, `MeshDetailLevel=0`; Detail 25 / Tree 75 / Billboard 30 / Density 0.35; `HazeStrength=0.35`, `VolumetricFog=false`; тени `HardOnly` 28 м, `SmallDecorShadows=false`, `PixelLightCount=0`, `PointLightsLevel=0` (все декоративные Light выключены, Emission остаётся).
- **Medium:** 68/170, 0.60, `LodBias=0.80`, `MaxLODLevel=0`; Detail 55 / Tree 140 / Billboard 55 / Density 0.60; `HazeStrength=0.62`, `VolumetricFog=false`; `HardOnly` 58 м, `SmallDecorShadows=false`, `PixelLightCount=2`, `PointLightsLevel=1` (ключевые огни: 181/285).
- **High:** 130/320, 1.0, `LodBias=1.15`, `MaxLODLevel=0`; Detail 110 / Tree 280 / Billboard 100 / Density 1.0; `HazeStrength=1.0`, `VolumetricFog=true`; `ShadowQuality.All` (мягкие) 95 м, `SmallDecorShadows=true`, `PixelLightCount=4`, `PointLightsLevel=2`, PostFx/Bloom 0.38.
- **Ultra:** 220/600, 1.0, `LodBias=1.60`, `MaxLODLevel=0`; Detail 180 / Tree 460 / Billboard 160 / Density 1.0; `HazeStrength=1.15`, `VolumetricFog=true`; `All` 150 м, 8 пиксельных огней, все 285 декоративных огней, Bloom 0.55.
- `WorldQualityManager`: кэширует `HorizonHaze`, в `ApplyPreset` вызывает `HorizonHaze.SetStrength(_profile.HazeStrength)` и пишет `HazeStrengthNow`; свойство `LandmarkDrawDistance => _profile.LargeDecorDistance * 1.5f` (143 / 255 / 480 / 900 м, т.к. у `Landmark_*` `DistanceScale = 1.5`).

### `HorizonHaze.cs`, `GameSettings.cs`, `PlanetTerrain.cs`, камеры
- `HorizonHaze`: поле `_strength = 1f`, `Strength`, `SetStrength(s)` (clamp 0…1.25); в `LateUpdate` альфа `_baseAlpha * _strength * calm`, где `calm` гасит дымку в бурю. Цвет и плотность `RenderSettings`-тумана не меняются — базовый Exp2-туман (видимость ~309 м) и видимость бури 3 м одинаковы на всех пресетах.
- `GameSettings.ApplyQuality`: кроме `lodBias`, теней, antiAliasing, URP-свойств теперь задаёт `QualitySettings.maximumLODLevel = q.MaxLODLevel` и `QualitySettings.terrainTreeDistance = q.TreeDistance`; детальные дистанции Terrain (`detailObjectDistance`, `detailObjectDensity`, `treeDistance`, `treeBillboardDistance`) применяются к каждому из 16 тайлов в `PlanetTerrain.SetQuality(q)` (вызывается из `WorldQualityManager.ApplyPreset` до EvaluateDecor).
- `PlayerRig`: `PlayerCamera.useOcclusionCulling = true`; `VanRig`: `CockpitCamera.useOcclusionCulling = true`, `MirrorCamera*` — true; `CockpitRadarScreen` и preview-камеры остаются с `false`.
- `SettingsPanel`: обновлено описание под меню качества (что меняется и что коллайдеры/геймплей не меняются).

### Тесты (итого 27/27 PlayMode)
- **`OptV031_Step4_GPUInstancing_LODGroups_Static_Occlusion_And_QualityPresets_CollidersIntact`:** 0 неинстансируемых материалов геометрии (13 715 рендереров / 1 132 материала); ≥1000 LODGroup (факт 1 748), 1 735/1 735 многочастного декора, все 16 ключевых категорий, у всех LODGroup ≥2 уровня и упрощённый LOD легче; все 1 897 `DecorTag`-корней Static, 13 034 статичных трансформа, 16/16 Terrain Static, `FloatingStone_1/BobRoot` и `CrystalVein.CorePart` не Static; Occlusion Area 2000×8000×525, `PlayerCamera`/`CockpitCamera.useOcclusionCulling`, 32 окклюзированных объекта на серпантине; 0 `MeshCollider`, 1 191 примитив, 16 `TerrainCollider`; монотонность профилей (дистанции, LOD Bias, Detail/Tree, Haze, плотность, тени, огни); для каждого из 4 пресетов — `QualitySettings.lodBias/maximumLODLevel/terrainTreeDistance/shadows/shadowDistance/pixelLightCount`, `Terrain.detailObjectDistance/Density/treeDistance/treeBillboardDistance` на всех тайлах, `ActiveLights` (0 / 181 из 285 / 285 / 285), свет кристального поля (выкл только на Low, Emission активен), тени флоры, `HazeStrengthNow`, `LandmarkDrawDistance`; отпечатки коллайдеров и жил (прочность/стадии/индексы/позиции) совпадают на всех пресетах, `AssertGameplayIntact`; 3 сравнительных скриншота `Logs/step4_quality_{low,high,ultra}.png`.
- Все прежние 26 тестов PlayMode (включая `GraphicsQuality`, `WorldV014`, `MapV029`, `WorldV030`, `RouteV028`, `TerrainV027`, `MiningV023`) проходят.

---

## 45. Сетевой кооперативный режим (Radmin VPN / LAN) · v0.32-dev — Unity Netcode for GameObjects 3.3.1 + UnityTransport

### Пакет и сборка
- `Packages/manifest.json`: `com.unity.netcode.gameobjects: 3.3.1` (зависимости `com.unity.netcode: 7.2.0`, `com.unity.transport: 6.7.0`); `LunarVan.Runtime.asmdef` и `LunarVan.Tests.PlayMode.asmdef` ссылаются на `Unity.Netcode.Runtime`.
- `Assets/Editor/CoopAssetSetup.cs` (`LunarVan.EditorTools.CoopAssetSetup.EnsureAssets`) вызывается из `PrototypeSetup.CreateSceneMenu`/`SetupAndTest`/`BuildWindows`: пересоздаёт префабы `Assets/Resources/Prototype/Coop/CoopSession.prefab` (`NetworkObject` + `CoopSessionNetwork`) и `CoopPlayer.prefab` (`NetworkObject` + `CoopPlayerNetwork`) и прописывает в YAML `GlobalObjectIdHash` стабильные значения (`0x434F4F50` / `0x504C4159`) — NGO требует настоящие prefab-ассеты с ненулевым hash.

### `CoopNetwork.cs` — статический менеджер и рантайм
- `CoopNetwork` (static): `DefaultPort = 7777`, `LastIpPrefKey = "lv_coop_last_ip"`, `MaxPlayers = 4`; поля `Manager` (`NetworkManager`), `Transport` (`UnityTransport`), `Session` (`CoopSessionNetwork`), `World`, `State` (`Offline/Hosting/Connecting/Connected/Error`), `Role` (`None/Host/Client`), `HostIp`, `JoinAddress`, `LastError`, `LastCopiedText`, событие `StateChanged`.
- `EnsureManager()`: создаёт неактивный `DontDestroyOnLoad`-объект `CoopNetworkRuntime`, добавляет `NetworkManager`, `NetworkConfig = new NetworkConfig()`, `UnityTransport` (`MaxPayloadSize = 64 КБ`, `MaxPacketQueueSize = 512`), `NetworkConfig.NetworkTransport = Transport`, `EnableSceneManagement = false`, `ConnectionApproval = false`, `ClientConnectionBufferTimeout = 10`, `TickRate = 30`; регистрирует префабы `CoopSession`/`CoopPlayer` из Resources (активные ассеты), подписывает колбэки `OnClientConnectedCallback`, `OnClientDisconnectCallback`, `OnTransportFailure`, `OnClientStopped`, добавляет `CoopNetworkRunner` и активирует объект.
- `StartHost(port=7777)`: `Transport.SetConnectionData("127.0.0.1", 7777, "0.0.0.0")` (слушает все интерфейсы, включая Radmin VPN 26.x.x.x), `Manager.StartHost()`, `Role = Host`, `HostIp = GetLocalRadminIPv4()`, `State = Hosting`, `SpawnSessionOnHost()` (инстанцирует `CoopSession`, `DontDestroyOnLoad`, `NetworkObject.Spawn()`).
- `StartClient(input, explicitPort=0)`: `ParseAddress` (IPv4 или IPv4:port), `SaveLastAddress` в PlayerPrefs, `Transport.SetConnectionData(ip, port, "0.0.0.0")`, `State = Connecting` («Подключение...»), `Manager.StartClient()`.
- `GetLocalRadminIPv4()`: перебор `NetworkInterface.GetAllNetworkInterfaces()` (Up, не Loopback/Tunnel), IPv4 unicast; адрес `26.*` — высший приоритет, иначе первый активный локальный IPv4, иначе `127.0.0.1`.
- `CopyHostAddress()`: `GUIUtility.systemCopyBuffer = HostIp + ":" + Port`, сохраняет `LastCopiedText` для тестов. `HostAddressText` — строка `IP:порт`.
- `TickRuntime()` (в `CoopNetworkRunner.Update`): таймаут подключения `ConnectTimeoutSeconds = 6 с` → `Manager.Shutdown()`, `State = Error`, `LastError = "Ошибка: сервер не найден"`; поздний вход: если клиент подключён, `Session.GameStarted` и открыт MainMenu → `OnGameStartCommand()`.
- `BindWorld(world)` (вызывается в конце `WorldBootstrap.Start`): `world.IsCoopClient = (Role == Client)`, `world.AutoSave.SetHostAuthority(!client)`, `Session.BindWorld(world)`; `_worldBound` защищает от повторной привязки.
- `StartGameAsHost()`: `Session.MarkGameStarted()` (`_gameStarted.Value = true`, `StartGameClientRpc()`) + `GameSession.StartCoopGame()`; у клиента RPC вызывает `CoopNetwork.OnGameStartCommand()` → `SceneManager.LoadScene("LunarVan_Prototype")`; при позднем входе клиент грузит сцену по `GameStarted`.
- `CancelConnect()`/`Shutdown()`: `Manager.Shutdown()`, уничтожение `CoopSession`, очистка `_proxies`, сброс роли/состояния; `GameSession.GoToMainMenu()` вызывает `CoopNetwork.Shutdown()`.
- `CoopNetworkRunner` (DontDestroyOnLoad) — `TickRuntime()` и внутриигровой `CoopHud` (панель справа сверху: `КООП · ВЫ ХОСТ · IP:7777 (Radmin VPN)`, число игроков, кнопка «СКОПИРОВАТЬ IP»; у клиента — адрес хоста).
- `PlayerSyncState : INetworkSerializable`: `flags` (1 inVan, 2 grounded, 4 sprint, 8 seated, 16 driving), `worldPos/worldRot`, `vanLocalPos/vanLocalRot`, `velocityX/velocityZ/speed`, `jumpCounter/landCounter/stepCounter/handUseCounter/equipmentMask`, `surface`, `FixedString64Bytes handItemId`. `VehicleSyncState : INetworkSerializable`: `flags` (1 parked, 2 driver), `driverClientId`, `position/rotation`, `linearVelocity/angularVelocity`, `steerSmooth`.
- `_proxies` (`Dictionary<ulong, CoopPlayerNetwork>`), `RegisterProxy`/`UnregisterProxy`/`FindProxy`/`ProxyCount` — реестр сетевых префабов игроков на машине.

### `CoopSessionNetwork.cs` — сессия, мир, буря, броневик, голос
- `NetworkVariable<bool> _gameStarted` (read Everyone, write Server), `GameStarted`; `OnNetworkSpawn` → `CoopNetwork.NotifySessionAvailable(this)`, хост подписывает `OnClientConnectedCallback`/`OnClientDisconnectCallback`.
- `BindWorld(world)`: хост — `SpawnProxy(NetworkManager.LocalClientId)` (свой префаб) и `SendFullSyncToAll()`; клиент — `_clientReadySent = false` (готовность уходит из `UpdateClient`).
- `ClientReadyServerRpc(RpcParams rpcParams = default)` (`[Rpc(SendTo.Server)]`): берёт `rpcParams.Receive.SenderClientId`, спавнит `CoopPlayer` именно этому клиенту (`SpawnWithOwnership(clientId, false)`) после загрузки его сцены и шлёт полный снимок. Это устраняет гонку загрузки сцен.
- `SpawnProxy(clientId)`: `Instantiate` активного `CoopPlayer`, `DontDestroyOnLoad`, `NetworkObject.SpawnWithOwnership(clientId, false)`; `OnServerClientDisconnected` убирает прокси.
- **Мир:** хост каждые `WorldSyncInterval = 0.75 с` собирает `CoopWorldSnapshot { takenPickups, checkpoints, mailboxesRead, miningJson }` (`WorldBootstrap.CaptureTakenPickupIndices/CaptureCheckpointFlags/CaptureMailboxReadFlags/CaptureMiningNetworkState`), при изменении `ApplyWorldClientRpc(json)` (`SendTo.NotServer`). Клиент применяет: `ApplyMiningNetworkState`, `ApplyCheckpointFlags`, `ApplyMailboxReadFlags`, `ApplyTakenPickupIndices`, синхронизирует локальные `_knownTaken`/`_knownRead`.
- Клиент в `UpdateClient`: новые подобранные предметы → `RequestPickupServerRpc(index)`; прочитанные почтоматы → `RequestMailboxServerRpc(index)`; рядом с следующим чекпоинтом (игрок/фургон) → `RequestCheckpointServerRpc(next)`; хост: `MarkPickupTakenNetwork`, `MarkMailboxReadNetwork`, `ActivateCheckpointFromNetwork(index)` (тост + автосохранение хоста). `UpdateCheckpoints` в `WorldBootstrap` на клиенте не выполняется (`IsCoopClient`).
- **Добыча/буровые:** `CrystalVein.ApplyHit` при `World.IsCoopClient && CoopNetwork.IsConnectedClient` → `CoopNetwork.NotifyLocalVeinHit` → `SubmitVeinHitServerRpc(veinIndex, damage, hitPoint, hitDir, bonusYield, toolId)` → хост `FindVeinByIndex(...).ApplyHit(...)` (авторитетный откол осколков) → снимок мира. `WorldBootstrap.SpawnDrillAt` на клиенте → `CoopNetwork.NotifyLocalDrillPlaced` → `SubmitDrillServerRpc(json)` → `ApplyMiningNetworkState(new MiningNetworkState { veins = null, drills = new[] { state } })` создаёт удалённую копию буровой.
- **Буря:** каждые `StormSyncInterval = 0.5 с` хост `ApplyStormClientRpc(JsonUtility.ToJson(StormManager.CaptureNetworkState()))` (`SendTo.NotServer`) → клиент `StormManager.ApplyNetworkState(...)` — единый таймер 20-минутной бури.
- **Системы броневика:** хост каждые `VehicleSystemsInterval = 0.15 с` сравнивает `Van.CaptureVehicleNetworkState()` с `_lastHostVehJson` и рассылает `ApplyVehicleSystemsClientRpc(json)` (`NotServer`); клиент в `UpdateClient` сравнивает свой снимок с `_lastClientVehJson`, при отличии `SubmitVehicleSystemsServerRpc(json)` → хост `Van.ApplyVehicleNetworkState(st)` + реле всем; клиент применяет `ApplyVehicleNetworkState` (шторки, лобовые створки, тумблеры/кнопки, заряд/сбои, дверь/трап, форсаж, гудок, радар).
- **Движение броневика:** водитель (хост или клиент) в `UpdateLocalDriverTransform` шлёт `VehicleSyncState` 20 Гц (`SubmitVehicleTransformServerRpc` → сервер релеит `ApplyVehicleTransformClientRpc` `SendTo.ClientsAndHost`; хост-водитель вызывает `ApplyVehicleTransformClientRpc` напрямую). Сервер игнорирует чужие снимки, если за рулём сам хост. На клиенте-не-водителе `VanRig.ApplyRemoteVehicleTransform(pos, rot, linVel, angVel, steer, parked)` включает `_remoteDriven`: кузов кинематический, плавно интерполируется (`Lerp/Slerp`, `k = 1 − exp(−14·dt)`), колёса крутятся по скорости; `parked=true` фиксирует конечную точку и выключает удалённое движение. При выходе водителя отправляется финальный снимок «припаркован».
- **Голос:** `SubmitVoiceServerRpc(float[] samples, int sampleRate, RpcParams p)` (клиент → сервер): хост проигрывает голос через `FindProxy(sender).Voice.PushPcm`, релеит `ApplyVoiceClientRpc(sender, samples, rate)` (`NotServer`) остальным; хост-говорящий вызывает `BroadcastVoiceFromHost` (тот же `ApplyVoiceClientRpc`). На клиенте чужой голос не проигрывается (`senderId == LocalClientId`).

### `CoopPlayerNetwork.cs` / `CoopVoiceChat.cs`
- `CoopPlayerNetwork` (NetworkBehaviour на `CoopPlayer`): `OnNetworkSpawn` регистрирует в `CoopNetwork._proxies`; `IsOwner` → `SetupOwner()` (отключает рендереры/камеры/слушатели, добавляет `CoopVoiceCapture`); иначе `TryBuildRemote()` (создаёт `RemoteVisual` → `PlayerBody.Create(..., false)` + `SetFirstPerson(false)` + `SetWorld` + `SetEquipment(true×5)` → `HandItemVisualizer.CreateRemote` → `CoopVoiceChat.InitializeRemote`; принудительно выключает все `Camera`/`AudioListener`).
- Владелец каждые 50 мс (`SendInterval`) шлёт `SubmitStateServerRpc(CaptureLocalState(PlayerRig, WorldBootstrap))`: мировые и локальные координаты (если `Mode != OnFoot`: `van.transform.InverseTransformPoint(player.position)`, `Quaternion.Inverse(van.rotation) * player.rotation`), скорость/флаги Animator, счётчики прыжков/приземлений/шагов/использования предмета, поверхность шага, id предмета в руках, маску 5 слотов экипировки (`Inventory.EquippedId(i) != null`). Профиль (`CharacterProfile.Current` JSON) отправляется при изменении и раз в 2 с (для поздних клиентов) через `SubmitProfileServerRpc`/`ApplyProfileClientRpc`.
- Сервер релеит `ApplyStateClientRpc` (`ClientsAndHost`); владелец свой эхо-снимок игнорирует. `ApplyRemoteState(PlayerSyncState)`:
  - **в салоне (`InVanSpace`)**: `transform.SetParent(van.transform, false)`, цели `_targetVanLocalPos/_targetVanLocalRot`, при входе — мгновенная установка в локальные координаты; в `UpdateRemote` локальная интерполяция (`Lerp/Slerp`, `k = 1 − exp(−18·dt)`) — прокси жёстко едет вместе с кузовом;
  - **на поверхности**: `SetParent(null, true)` и мировые цели, при выходе — мгновенная установка; в `UpdateRemote` мировая интерполяция (`k = 1 − exp(−16·dt)`).
  - Анимация: `PlayerBody.AnimateLocomotion(velX, velZ, speed, grounded, sprint, jump, land, dt)`; шаги: при росте `stepCounter` — `FootstepSystem.PlayRemoteFootstep(transform, surface, sprint)` (3D, spatialBlend=1, группа SFX); приземление — `FootstepSystem.PlayRemoteLanding`; предмет — `HandItemVisualizer.ApplyNetworkItem(itemId, useCounter)`; экипировка — `PlayerBody.SetEquipment(...)` по 5 битам.
- `CoopVoiceChat`: `AudioSource` (spatialBlend=1, loop, playOnAwake=false) + `AudioManager.ApplyVoiceChatSource(Source)` → `outputAudioMixerGroup = AudioManager.VoiceChatGroup`; `PushPcm(float[], sampleRate)` складывает чанки в очередь, `Update` создаёт потоковый `AudioClip.Create("CoopVoiceStream", sampleRate*2, 1, sampleRate, false)` и пишет `SetData` в кольцевой буфер. `CoopVoiceCapture`: `Microphone.Start(null, true, 1, 16000)`, читает новые сэмплы, копит по 640 сэмплов (40 мс) и шлёт `CoopNetwork.SendVoiceChunk(chunk, 16000)`; при отсутствии микрофона/ошибке тихо отключается.

### `MainMenuController.cs` / `SaveSystem.cs` / `WorldBootstrap.cs` / `VanRig.cs` / `CrystalVein.cs`
- Главное меню: кнопка **«СОЗДАТЬ КОМНАТУ»** (`OpenRoom` → `CoopNetwork.StartHost(7777)`, показывает лобби) и рядом **«ПРИСОЕДИНИТЬСЯ»** (`OpenJoinDialog`). Публичные свойства для тестов: `RoomPanel`, `JoinPanel`, `JoinIpInput`, `JoinStatusText`, `RoomStatusText`, `HostIpText`, `LobbySlotTexts`, `CopyIpButton`, `JoinCancelButton`, `StartHostButton`, `JoinConnectButton`.
- Лобби: `IpBox` с `HostIpText` («Ваш IPv4 (Radmin VPN): IP:7777»), `CopyIpButton` → `CopyHostIp()` (`CoopNetwork.CopyHostAddress`), `_roomStatus`, 4 слота (`ХОСТ · вы · готов`, `ИГРОК N · подключён/свободно`), `StartHostButton` «НАЧАТЬ ЭКСПЕДИЦИЮ» → `StartHostGame()` (`CoopNetwork.StartGameAsHost()`), «← НАЗАД» → `CloseRoom()` (`CoopNetwork.Shutdown()`).
- Окно клиента: `InputField` (`text` из `CoopNetwork.LoadLastAddress()`), плейсхолдер `26.x.x.x:7777`, «ПОДКЛЮЧИТЬСЯ» → `ConnectFromJoinDialog()` (валидация `ParseAddress`, `SaveLastAddress`, `StartClient`), «ОТМЕНА» → `CancelJoinDialog()` (`CancelConnect`, закрытие), статусы обновляются в `Update` (`RefreshJoinUi`: «Подключение...», «Ошибка: сервер не найден» / `LastError`, «Подключено... Ожидание старта...»); Esc закрывает окно/отменяет.
- `SaveSystem.GameSession`: `StartCoopGame()` (без загрузки сейва) и `GoToMainMenu()` с `CoopNetwork.Shutdown()`.
- `WorldBootstrap`: `IsCoopClient`, пропуск `UpdateCheckpoints` на клиенте, `CoopNetwork.BindWorld(this)` в конце `Start`, сетевые помощники `CaptureTakenPickupIndices/MarkPickupTakenNetwork/ApplyTakenPickupIndices`, `CaptureCheckpointFlags/ApplyCheckpointFlags/ActivateCheckpointFromNetwork/TryGetNearbyNextCheckpoint`, `CaptureMailboxReadFlags/MarkMailboxReadNetwork/ApplyMailboxReadFlags/CaptureReadMailboxIndices`; `WorldPickup.Index`; хуки `CoopNetwork.NotifyLocalDrillPlaced` в `SpawnDrillAt`.
- `VanRig`: `SteerSmoothNow`, `RemoteDriven`, `ApplyRemoteVehicleTransform(...)`; в `Update` ветка `_remoteDriven` (кинематический кузов, плавная интерполяция, руль/колёса, дверь/трап/системы) до локального ввода; `Teleport` сбрасывает `_remoteDriven`.
- `CrystalVein.ApplyHit`: при `World.IsCoopClient && CoopNetwork.IsConnectedClient` вызывает `CoopNetwork.NotifyLocalVeinHit`.

### Тесты (итого 28/28 PlayMode)
- **`CoopV032_RadminVpn_HostLobby_DirectIP_JoinUI_ParentSpaceSync_And_SinglePlayerSafe`:** кнопки «СОЗДАТЬ КОМНАТУ»/«ПРИСОЕДИНИТЬСЯ»; `StartHost()` (IsServer+IsClient, порт 7777, `EnableSceneManagement=false`, `CoopSession` заспавнена, IP определён `GetLocalRadminIPv4`, `HostAddressText` с :7777, лобби показывает IP, 4 слота, копирование в буфер); старт экспедиции → мир загружен, `IsCoopClient=false`, `AutoSave.IsHostAuthority=true`, префаб хоста заспавнен, у него 0 включённых чужих камер/слушателей, `CoopHud` показывает IP; Parent-Space Sync тестового удалённого прокси (`TryBuildRemote`): в салоне `parent == Van.transform`, локальная позиция (0.85,0.95,1.72), при сдвиге кузова на 12 м прокси едет вместе, 5/5 слотов экипировки, предмет `laser_cutter`, голосовой `AudioSource.outputAudioMixerGroup == AudioManager.VoiceChatGroup`, 0 чужих камер/слушателей; выход на поверхность → `parent == null`, мировая позиция точная; `VanRig.ApplyRemoteVehicleTransform` — `RemoteDriven`, `InputEnabled=false`, кинематический Rigidbody, плавное движение к цели, финальная парковка; JSON-снимки жил (18,4 КБ), бури (`nextStormAt=1200`), мира (20,6 КБ), `AutoSave.SaveNow` клиента отклоняется; выход в меню закрывает кооп; окно «Присоединиться»: неверный IP, сохранение `127.0.0.1:1` в PlayerPrefs, «Подключение...», таймаут → «Ошибка: сервер не найден» в UI, «ОТМЕНА» → Offline, повторное открытие подставляет сохранённый IP; одиночная игра запускается без коопа, 9 чекпоинтов/почтоматов, 0 сетевых прокси, фургон на стоянке. Скриншоты `Logs/coop_v032_host_lobby.png`, `Logs/coop_v032_join_error.png`.
- Все прежние 27 тестов PlayMode (включая `GraphicsQuality`, `MiningV023`, `StormV015`, `OptV031`, карту `TerrainV027`/`RouteV028`/`WorldV030`) проходят.

---

## 46. Броневик · v0.33-dev — устранение клиппинга колёс с кузовом и арками

### `VanRig.cs` — колея, угол руля, арки и верхний ход подвески
- **Колея:** `MountHalfTrackX = 1.58f` (было 1.33) — массив `_mounts` = `(±1.58, 0.92, 2.70)` передние и `(±1.58, 0.92, -2.55)` задние; это точки лучей raycast-подвески (аналог `WheelCollider` в нашей реализации — отдельных `WheelCollider` в проекте нет). `WheelOutset = 0.54f` без изменений; `WheelCenterX = MountHalfTrackX + WheelOutset = 2.12f` (было 1.87). Визуальные пивоты `Wheel0..3` создаются в `restLocal.x = ±WheelCenterX` и каждый `LateUpdate` ставятся по `mount/raycast hit + up*WheelRadius + outset` — синхронно с точками подвески, без смещения.
- **Угол поворота:** `public const float MaxSteerAngleDegrees = 25f` (было 28°): в `FixedUpdate` `_steerSmooth = Lerp(_steerSmooth, _steer * MaxSteerAngleDegrees, 1 - exp(-8·dt))`; в ветке удалённого управления `_steerSmooth = _steer * MaxSteerAngleDegrees`; визуальный поворот передних колёс и `SteerSmoothNow` для сети используют этот же предел. Физика руля/тяги/тормозов/сцепления не менялась.
- **Арки (`BuildFender`):** `FenderCenterY = 0.74f` (было 0.60), `FenderArcRadius = 0.94f` (было 0.87), `FenderWidthX = 1.08f` (было 0.74), центр `cx = side * (WheelCenterX + 0.02f) = ±2.14`. Сегменты дуги `Arch0..6` имеют размер `(FenderWidthX, 0.08, 0.45)`; внешние болты на `cx + side*(FenderWidthX*0.5 - 0.015)`; верхняя накладка `(FenderWidthX - 0.14, 0.035, 1.08)` на `y = cy + radius + 0.06`; жёлтая полоса/швы расширены. Фактические границы арки в осях кузова: X ≈ 1.60…2.69.
- **Верхний ход подвески:** `SuspensionMaxWheelLocalY = 0.86f`; в `LateUpdate` после расчёта `wheelPos` (`hit.point + up*WheelRadius + outset` либо отбой) позиция переводится в локальные оси кузова; если `localY > SuspensionMaxWheelLocalY`, `localY` ограничивается и колесо возвращается в мир. Это визуальный bump-stop: на кочках шина (радиус с протектором 0.76 → верх на 1.62) не пробивает внутренний верх арки (0.74 + 0.94 − 0.04 = 1.64) и не уходит в пол кабины. Силы пружины/демпфера, `SuspensionRest`, жёсткости и вся физика `FixedUpdate` не изменены.
- **Геометрия зазора:** внутренняя стенка салона `x = ±1.535` (борт центр ±1.58, толщина 0.09); край шины на вывороте 25°: `2.12 − (0.26·cos25° + 0.76·sin25°) ≈ 1.563` > 1.535 — в салон не заходит; наружная кромка `2.12 + 0.557 ≈ 2.677` перекрыта аркой до 2.69.

### Тест (итого 29/29 PlayMode)
- **`VanV033_SteeringTireClearance_Track_SuspensionTop_And_PhysicsIntact`:** проверяет `MountHalfTrackX = 1.58`, `WheelCenterX = 2.12`, 4 точки подвески и 4 визуальных колеса на новой колее, предел `MaxSteerAngleDegrees` 25–30°, запас в покое и верхнюю точку сжатия (`tireTopAtMax < archInnerTop`), полный выворот через `ApplyRemoteVehicleTransform(steer=1, parked=false)` (фактический `SteerSmoothNow` 22…25°), границы расширенной арки `Fender_R_2.7` (`max X > 2.62`, `min X < 1.66`), крайние точки геометрии шины (цилиндр r=0.76, полуширина 0.26) в осях кузова для обоих передних колёс (внутренняя точка > 1.535 / < −1.535 — не входит в салон; внешняя перекрыта аркой) и задних колёс, скриншот `Logs/van_v033_steer_right.png`, сохранность `VehiclePowerSystem` (только естественный расход заряда), двери/шторок/радара/кабины. `VanV017` обновлён под новую колею (mounts 1.53…1.63, колёса 2.05…2.2), `RouteV028` — под фактическую ширину фургона с расширенными арками (6,2 м; запас на мосту 9,0 м — по ~1,4 м с каждой стороны).

---

## 47. Lunar Board · v0.34-dev — переименование, чистка Верстака/Инвентаря, динамический баннер заданий и визор-HUD

### Название проекта и Главное меню
- `ProjectSettings/ProjectSettings.asset`: `productName: Lunar Board`; `PrototypeSetup.BuildWindows` выставляет `PlayerSettings.productName = "Lunar Board"`. Пункты меню Unity переименованы в `Lunar Board/...` (`AudioAssetSetup`, `AnimatorAssetSetup`, `CoopAssetSetup`, `LunarTerrainAssetSetup`, `PrototypeSetup`, `CraftingRecipe.CreateAssetMenu`).
- `MainMenuController.BuildUi`: `Kicker = "LUNAR BOARD · КООПЕРАТИВНАЯ ЭКСПЕДИЦИЯ"`; `Title = "LUNAR BOARD"` (62 pt, смещён выше), под ним `TitleAccent` 300×6 (Accent) и `TitleAccentCyan` 70×6; `Subtitle` — новая подпись без старого названия; `Footer = "LUNAR BOARD · v0.34-dev · кооп по Radmin VPN (IPv4:7777) · 8 км · 4 биома · один экипаж"`; заголовки лобби/подключения «LUNAR BOARD · КООПЕРАТИВНАЯ КОМНАТА (Radmin VPN / LAN)» и «LUNAR BOARD · ПОДКЛЮЧЕНИЕ К КОМНАТЕ». `PauseMenu` Sub → «LUNAR BOARD · экспедиция приостановлена. Мир ждёт.», `TutorialManager` Header → «LUNAR BOARD · БОРТОВОЙ ИНСТРУКТАЖ», `WorldBootstrap.ShowMap` → «LUNAR BOARD · ОРБИТАЛЬНАЯ КАРТА · ЗАПУСК».

### `CraftingPanel.cs` — чистый интерфейс верстака
- В `Build` удалены `T("Sub", _panel, "Лунная экспедиция · переработка ресурсов…")`, `_invSummary = T("InvSummary", ...)` и `T("Footer", _panel, "E / Esc — закрыть верстак…")`; в `BuildWorkspace` удалены `T("Sub", ... «Здесь собираются детали…»)` и `_wsHint`; в `BuildDetail` удалена `T("DetailFooter", ... «Закрыть верстак: E или Esc…»)`; `BuildWorkspaceText` больше не добавляет `BuildInventorySummary(inv)` («В РЮКЗАКЕ: …»). Остались заголовок «ВЕРСТАК · КРАФТ-ТЕРМИНАЛ», вкладки, каталог, карточки, панель рецепта (иконка, название, tier, описание, ингредиенты, результат, статус, кнопка «СКРАФТИТЬ», прогресс) и кнопка «ЗАКРЫТЬ». Логика `CraftingSystem`/рецептов/тултипов не менялась.

### `GameUI.cs` — окно «Полевой рюкзак» и 5 слотов экипировки
- `BuildInventory`: `_invTitle` = **«Полевой рюкзак»**, `_invSub` не создаётся; удалены `_invInfo` («Выбрано: —…»), `ActionHint` и `_invFooter` («Tab / I / Esc…»). `_useButton` сохранена (подпись меняется в `RefreshInventoryUI`: ИСПОЛЬЗОВАТЬ/НАДЕТЬ/ЗАПРАВИТЬ БАЛЛОН/ИСПОЛЬЗОВАТЬ ФИЛЬТР).
- `BuildCharacterPreview`: `Label` = **«Персонаж»**; `Caption` «Типовая модель · кастомизация позже» удалён; `PreviewImage` растянут `offsetMin=(8,10)`.
- Слоты экипировки: ячейка `EquipSlot{e}` 150×118, шаг 120 (`ey = 128 + e*120`); `Label` с точными названиями `{"Голова","Куртка","Штаны","Обувь","Рюкзак"}`, `TextAnchor.UpperCenter`, rect `offsetMin(4,-23)`/`offsetMax(-4,-5)`; `_equipIcons[e]` 60×60, anchor/pivot `(0.5,0.5)`, `anchoredPosition=(0,-2)` — по центру ячейки; `_equipNames[e]` создаётся скрытым (`SetActive(false)`, текст пуст) и в `RefreshInventoryUI` принудительно остаётся пустым/неактивным; `_equipExtras[e]` (`O₂ …%` / `ФИЛЬТР …%`) внизу, `O2BarBg` 110×6 на Y=17; тултипы `UiTooltipTrigger`/`ItemTooltipSystem` и `UiRightClick`/`Button` сохранены.
- Проверка вёрстки: локальный зазор между низом `Label` и верхом `Icon` ≥ 5 px, центры `Label`/`Icon` по X совпадают с центром ячейки (±1,2/1,5 px), `Icon` по Y ±3,2 px, ширина 60 px.

### `GameUI.cs` — визор-HUD, динамический баннер заданий и стек уведомлений
- `Build()` создаёт `_hudRoot` (`HudRoot`, на весь Canvas, прозрачный, без raycast) и вызывает `BuildHud(_hudRoot)`; все датчики/баннеры/слоты/тост/буря/виньетка/автосохранение находятся внутри `HudRoot`. `_promptPanel` создаётся в `root.parent` (Canvas), т.е. **вне** `HudRoot`. Инвентарь/записка/карта/верстак/пауза — отдельные корни/Canvas.
- `UpdateVisorVisibility()` (в `Update`): `bool helmetOn = Player == null || Player.HelmetEquipped; if (_hudRoot.activeSelf != helmetOn) _hudRoot.SetActive(helmetOn);` — при снятом шлеме в слоте «Голова» весь игровой HUD скрыт (чистый экран), подсказка прицела, инвентарь, верстак и пауза работают. Публичные свойства: `HudVisible`, `ObjectiveBannerVisible`, `ObjectiveBannerTitle/Text`, `ObjectiveBannerRemaining`, `ObjectiveBannerAlpha`, `ObjectiveBannerRoot`, `LeftStackRoot`, `AssistantRoot`.
- `LeftTopStack` (anchored top-left 24,-20, ширина 520): `VerticalLayoutGroup` (`childControlWidth/Height=true`, `childForceExpandWidth=true`, `childForceExpandHeight=false`, `spacing=6`) + `ContentSizeFitter` (`verticalFit=PreferredSize`). Внутри сверху `_objectiveRoot`, ниже `_assistantRoot`; при `SetActive(false)` верхнего баннера нижний автоматически поднимается.
- `_objectiveRoot`: `CanvasGroup` (alpha 0..1), `VerticalLayoutGroup` (padding 12/12/6/7, spacing 1, childControlWidth/Height=true, forceExpandWidth=true), `ContentSizeFitter` (verticalFit=PreferredSize); `_objectiveTitle` 18 pt Accent, `_objectiveSub` 13 pt Ink, оба Wrap/Overflow, lineSpacing 0.92/0.95, `LayoutElement` preferredHeight (title 22; sub пересчитывается `MeasureTextHeight`).
- `MeasureTextHeight(Text t, float width)`: `TextGenerationSettings` + `cachedTextGeneratorForLayout.GetPreferredHeight(...) / pixelsPerUnit`, минимум `fontSize + 4`.
- `SetObjective(title, subtitle)`: если текст совпадает с `_objectiveLastTitle/_objectiveLastSub` — выход (не перезапускать таймер); иначе обновляет тексты, `LayoutElement.preferredHeight` саба, `_objectiveUntil = now + ObjectiveVisibleSeconds (5f)`, `_objectiveShownAt = now`, alpha=0, `SetActive(true)`, `LayoutRebuilder.ForceRebuildLayoutImmediate(_leftStack)`.
- `UpdateObjectiveBanner()`: `remain = _objectiveUntil - now`; при `remain <= 0` alpha=0, `SetActive(false)`, пересчёт стека; иначе `alpha = min(clamp((now - shownAt)/0.25), clamp(remain/0.5))` (плавное появление 0,25 с / исчезновение 0,5 с).
- `WorldBootstrap.UpdateObjective`: кэширует `_lastObjectiveTitle/_lastObjectiveGoal` и вызывает `UI.SetObjective` только при изменении строки (иначе таймер 5 с сбрасывался бы каждый кадр).
- `_assistantRoot`: `VerticalLayoutGroup` + `ContentSizeFitter(verticalFit=PreferredSize)`, padding 14/14/7/8, spacing 2; заголовок 11 pt Cyan, `_assistantText` 14 pt Ink Wrap, `LayoutElement` preferredHeight пересчитывается в `ShowAssistantHint(..., 492f)`. `ShowAssistantHint/HideAssistantHint` и таймер 5,5 с (fadeIn 0,18 / fadeOut 0,45) сохранены; `AssistantHintVisible/Text/Id` работают как раньше.

### `PlayerRig.cs` — удаление старых дефолтных подсказок
- Удалены: `EnterVan` Toast «Вы вошли в фургон. Идите к водительскому сиденью…»; `EnterDriving` Toast «За рулём. W/S — газ и тормоз…»; общая подсказка `UpdateInVan` «WASD — ходить по салону…» (теперь `ShowPrompt("")`); подсказки у ступеней/после выхода «Спуститесь по ступеням…», «Подойдите к ступеням…», «Поднимитесь по ступеням…» (`ShowPrompt("")`), `ExitVan` — `ShowPrompt("")`. Интерактивные подсказки прицела (кресла, дверь, бронешторки, верстак, кнопки) и все `TutorialManager`/`ContextHintManager`/`ItemTooltipSystem` сохранены.

### Тесты (итого 30/30 PlayMode)
- **`UiV034_LunarBoard_Rename_CleanCraftInventory_DynamicObjectiveStack_And_VisorHud`:** `Application.productName == "Lunar Board"`; в меню заголовок «LUNAR BOARD», нет «Лунный фургон»; вёрстка верстака без Sub/InvSummary/Footer/DetailFooter/Workspace-описаний, вкладки переключаются; инвентарь — заголовок «Полевой рюкзак», превью «Персонаж», нет Sub/Caption/ActionHint/Footer/Info, 5 слотов с заголовками Голова/Куртка/Штаны/Обувь/Рюкзак по центру, иконки 60 px по центру, зазор ≥ 5 px, названия скрыты, тултипы на месте; баннер задания — `VerticalLayoutGroup`+`ContentSizeFitter`, 5 с авто-скрытие, повтор того же текста не сбрасывает таймер, высота 66,6 → 128,9 px на коротком/длинном тексте, стек ассистента поднимается на ΔY ≈ 52 px; визор-HUD — при шлеме виден, после снятия шлема в герметичной кабине `HudVisible=false` и датчики/погода/баннеры/слоты неактивны, `ShowPrompt`/инвентарь/верстак/пауза работают, после надевания шлема HUD возвращается; `TutorialManager`/`ContextHintManager`/`ItemTooltipSystem` на месте. Скриншоты `Logs/mainmenu_lunar_board.png`, `Logs/inventory_clean_v034.png`.
- Обновлены `Survival_Equipment_Oxygen_Filter_And_Crystals` (скрытые названия слотов, HUD скрыт без шлема, возвращается после надевания) и все прежние 29 тестов проходят (всего **30/30**).

---

## 48. Родные руки и анимация доставания из-за спины · v0.35-dev

### Единая точка крепления и видимость от 1-го/3-го лица
- `HandItemVisualizer` переписан: **нет** `FirstPersonHandSocket` на камере и **нет** отдельной `FirstPersonItem`-модели (`FirstPersonSocket => null`, `FirstPersonModel => null`). `CreateHandSocket(PlayerBody)` создаёт `ThirdPersonHandSocket` (алиас `HandSocket`) как дочерний к `PlayerBody.RightHandSocket` и для локального, и для удалённого игрока. Все модели (`HandItemModels.Build`) — дети этого сокета; `HeldModel`/`ThirdPersonModel`/`FirstPersonModel`-совместимость: `HeldVisible`/`ThirdPersonVisible`/`FirstPersonVisible` — это одна и та же активная модель в кисти.
- Локальное тело в первом лице: `PlayerRig.UpdateBody` → `_body.SetFirstPerson(true)` (скрыт только `_headRoot`), куртка/руки/перчатки активны; `PlayerBody` добавил `FirstPerson`, `HeadHidden`, `ArmsVisible`, `RightArm`, `RightElbow`. `PlayerCamera` не содержит рендереров.
- `HandItemModels`: добавлена модель `cassette`/`tape` (корпус, этикетка, катушки, окошко). Масштабы в `HandItemVisualizer.ModelScale`: pickaxe 0.68, minidrill 0.78, reinforced_cutter 0.86, cassette 1.10, остальные 0.82.
- `BobOffset`/`SwayEuler`/`Use01` теперь применяются к `HeldModel.transform` (локальные позиция/поворот в кисти) поверх анимации руки. `PlayerRig.GetUsePosition` и луч добычи используют `HandItems.HandSocket`.

### Animator: слой `RightArmEquip` (Avatar Mask правая рука + плечо)
- `AnimatorAssetSetup.EnsureAnimatorAssets()`:
  - создаёт `Assets/Resources/Prototype/Anim/RightArmEquip.mask` (`AvatarMask` с путями `ArmR`, `ArmR/ArmRElbow`, `ArmR/ArmRElbow/HandSocket`);
  - клипы `RightArmReachFromRest` (0.22 с Rest→Back), `RightArmPutToBack` (0.22 с Hold→Back), `RightArmBringForward` (0.25 с Back→Hold), `RightArmHold` (Hold, 2 ключа), `RightArmReturn` (0.20 с Back→Rest). Позы считаются IK `SolveArmPose(target, bendHint, itemDir)`: `HoldHandTarget=(0.22,1.50,0.69)`, `BackHandTarget=(0.30,1.60,-0.28)`, `HoldItemDirection=(-0.08,0.28,0.96)`; плечо `(0.35,1.45,0)`, предплечье `(0,-0.38,0.07)`.
  - контроллер получает параметры-триггеры `EquipDraw`, `EquipPutAway`, слой 1 `RightArmEquip` (Override, defaultWeight 1, avatarMask), состояния `EquipIdle` (motion=null, default), `EquipReachBack`, `EquipPutToBack`, `EquipBringForward`, `EquipHold`, `EquipReturn` (`writeDefaultValues=false`).
- `PlayerBody`: `EquipLayerIndex=1`, `EquipLayerReady`, `PlayEquipState(int stateHash, float normalizedTime)`, `SetEquipLayerWeight(float)`, `EquipLayerWeight`. При `PlayEquipState(EquipIdle)` вес слоя ставится 0 → базовый Locomotion снова управляет правой рукой; в `EquipHold`/переходах вес 1 → слой перекрывает только правую руку, ноги/корпус/левая рука продолжают ходьбу/бег/прыжок.

### `HandItemVisualizer`: фазы, убирание, спам
- Константы: `ReachSeconds=0.22`, `BringSeconds=0.25`, `ReturnSeconds=0.20`. Публично: `CurrentItemId` (целевой/актуальный, для сети), `SocketItemId` (фактически созданная в кисти модель), `HeldModel`, `HeldVisible`, `HandSocket`, `EquipCounter`, `IsEquipAnimating`, `Phase` (`EquipPhase.Idle/ReachingBack/BringingForward/Returning`), `Stowed`.
- `RefreshNow(force)`: опрашивает `Inventory.SelectedQuickItem()` и `SelectedQuick`; при смене слота/предмета (не `force`) запускает `BeginEquip(target, local:true)`; при `force` (старт, расход кристалла, установка бура) — мгновенный `ApplyImmediateLocal` без анимации. `ToggleStow()` (повторная цифра/клик по активному слоту) переключает `_stowed` и запускает анимацию убирания/доставания того же предмета.
- `BeginEquip`: при активной корутине (`wasBusy`) — `StopEquipRoutine()` (`StopCoroutine` + `ResetTrigger`), немедленно `DestroySocketModel()`, затем `PlayEquipState(holdingVisual ? EquipPutToBack : EquipReachBack, 0f)` (внутри `ResetTrigger` + `SetEquipLayerWeight(1)` + `Animator.Play(hash, 1, 0f)`) и `StartCoroutine(EquipRoutine(target))`. `EquipRoutine`: `WaitForSeconds(ReachSeconds)` → `ApplySocketItem(target)` (уничтожает старую модель, строит новую или ничего) → если target не пуст: `EquipBringForward` → `WaitForSeconds(BringSeconds)` → `EquipHold`; иначе `EquipReturn` → `WaitForSeconds(ReturnSeconds)` → `EquipIdle`.
- Сетевое API: `ApplyNetworkItem(id, useCounter)` — мгновенно (совместимость v0.22); `ApplyNetworkEquip(targetId, equipCounter, useCounter)` — первое состояние применяет мгновенно, при росте `equipCounter` запускает `BeginEquip(targetId, local:false)` (та же анимация без инкремента счётчика), иначе синхронизирует использование. `PlayUseAnimation/UseCounter/Use01` сохранены.
- `HandItemModels`: `laser_cutter`, `reinforced_cutter`, `crystal`, `rad_filter`, `minidrill`, `cassette` и др. — все привязываются к одному сокету `RightHandSocket`.

### Выбор слотов и сеть
- `PlayerRig.HandleQuickSlots`: цифра на том же активном слоте → `HandItems.ToggleStow()` (тост «Убрано в рюкзак…» / «Достаём из рюкзака…»); другой слот → `Inventory.SelectedQuick=i; HandItems.RefreshNow(); UI.RefreshHotbar();`.
- `GameUI.OnQuickSlotClicked`: после выбора/обмена/снятия вызывает `Player.HandItems.RefreshNow()` (та же анимация доставания/убирания). `PlayerRig.TryRefuelFromCrystal` вызывает `HandItems.RefreshNow(true)` после расхода; `WorldBootstrap` уже вызывает `RefreshNow(true)` при установке мини-буровой.
- `CoopNetwork.PlayerSyncState`: поле `handEquipCounter` (+ `NetworkSerialize`). `CoopPlayerNetwork`: `_lastHandEquip`, `CaptureLocalState` заполняет `handEquipCounter` и `handItemId = HandItems.CurrentItemId`; `ApplyRemoteState` при изменении любого из `handEquipCounter/handItemId/handUseCounter` вызывает `_hand.ApplyNetworkEquip(...)`. `PlayerRig.PlayerNetworkState`/`CaptureNetworkState`/`ApplyNetworkState` также содержат и используют `handEquipCounter`.

### Тесты
- Новый `PlayerV035_NativeHands_BackDrawAnimation_SpamCancel_And_CoopSync` (см. раздел README v0.35). Обновлён `PlayerV022_Animator_BlendTree_HandItems_Landing_And_Network` (секция 3: без сокета на камере, единый RightHandSocket, фазы/убирание/Idle, viewport-проверка 1-го лица, скриншоты) и тайминги `PlayerV023_...` (ожидание 0.55 с после выбора слота). Итого **31/31** PlayMode.

---

## 49. Двухручная анимация шлема · v0.36-dev

### Флаг занятости и маршруты ввода (`PlayerRig`)
- Публично: `public const float HelmetAnimSeconds = 0.95f`, `HelmetActionMoment = 0.60f`, `public bool isHelmetAnimating { get; private set; }`, `IsHelmetAnimating`, `previousActiveSlotIndex`, `HelmetTargetOn`, `HelmetAnimCounter`.
- `BeginHelmetTransition(bool wear, int fromSlot, string toast)`: при `isHelmetAnimating` возвращает `false` (игнор). Иначе: `previousActiveSlotIndex = Inventory.SelectedQuick`; `HandItems.SuspendForHelmet()`; `isHelmetAnimating = true`; `HelmetAnimCounter++`; `_body.SetHelmetLayerWeight(1f)`; `_body.PlayHelmetState(hash("HelmetRemove"/"HelmetWear"), 0f)`; запускает `HelmetTransitionRoutine`.
- `HelmetTransitionRoutine`: `WaitForSeconds(0.60f)` → `ApplyHelmetStateChange(wear)` (реальное снятие/надевание: `Inventory.TryUnequip(Head)` или `TryEquipFromSlot(hi, Head)`, `_helmetOn`, фильтр при снятии шлема, тост, `RefreshEquipmentUI()` → визуал тела/превью/HUD + `equipmentMask` для сети) → `WaitForSeconds(0.35f)` → `_body.PlayHelmetState(HelmetIdle)` + `SetHelmetLayerWeight(0f)` → `isHelmetAnimating = false` → `Inventory.SelectedQuick = previousActiveSlotIndex` → `HandItems.RestoreAfterHelmet()` → `RefreshEquipmentUI()`.
- Точки входа: `ToggleHelmetInVan` (H в салоне/за рулём; предварительные проверки двери/шторок/места), on-foot H (надеть снятый шлем на поверхности), `TryUnequipEquipment(Head)`, `TryEquipFromInventory(mainIndex, Head)`. Все они при `isHelmetAnimating` игнорируются; `TryInsertFilterIntoSlot`, `HandleQuickSlots` — тоже. `GameUI.OnEquipSlotClicked` игнорирует клики по слоту `Head`, `OnQuickSlotClicked`/`OnUseButtonClicked` игнорируются во время анимации. `RespawnRoutine` отменяет анимацию шлема (`StopCoroutine`, флаг false, `_body.StopHelmetMotion()`, `HandItems.RestoreAfterHelmet()`).
- `UpdateBody`: на время `isHelmetAnimating` тело ставится на 0.20 м позади камеры (обычно 0.40 м), чтобы грудь была за камерой и обе руки были видны от 1-го лица; голова/шлем скрыты как обычно.

### Анимация (`AnimatorAssetSetup`, `PlayerBody`)
- `HelmetHands.mask`: 5 активных путей — `ArmL`, `ArmL/ArmLElbow`, `ArmR`, `ArmR/ArmRElbow`, `ArmR/ArmRElbow/HandSocket`.
- Слой 2 `HelmetHands` (Override, AvatarMask = маска обеих рук), состояния `HelmetIdle` (motion=null, default), `HelmetRemove`, `HelmetWear` (FP-клипы), `HelmetRemoveTP`, `HelmetWearTP` (3-е лицо).
- Клипы 0.95 с: ключи `0 / 0.34 / 0.52 / 0.62 / 0.95`; `HelmetRemove`: Rest → FPHead → FPUp → FPUp → Rest; `HelmetWear`: Rest → FPUp → FPHead → FPHead → Rest; TP-версии с целями у шлема на голове (`HelmetHeadTarget* = ±0.17,1.66,0.20`, `HelmetUpTarget* = ±0.19,1.77,0.27`), FP-цели в кадре 1-го лица (`±0.24,1.72,0.74` и `±0.24,1.78,0.74`). IK: `SolveHelmetArm(side, target, hint)` + `HelmetHandsPose`.
- `PlayerBody`: `HelmetLayerIndex=2`, `HelmetLayerReady`, `PlayHelmetState`, `SetHelmetLayerWeight`, `HelmetLayerWeight`, `PlayHelmetMotion(wear, totalSeconds)` (для удалённых: TP-клипы + автосброс веса), `StopHelmetMotion`.

### Предмет в руке на время шлема (`HandItemVisualizer`)
- `SuspendForHelmet()`: сохраняет `_helmetSuspendedItemId = _desiredItemId (или _socketItemId)`, `StopEquipRoutine()`, `DestroySocketModel()`, `_desiredItemId = _socketItemId = ""`, `VisualKey=""`, `_stowed=false`, `PlayEquipState(EquipIdle)` (вес слоя 1 = 0), `_helmetSuspended = true`. Публично: `HelmetSuspended`, `HelmetSuspendedItemId`.
- `RestoreAfterHelmet()`: снимает `_helmetSuspended`, `_desiredItemId = item`, `VisualKey`, `ApplySocketItem(item)` в `RightHandSocket`, `PlayEquipState(EquipHold)` (вес 1), `_lastSlot = SelectedQuick`, `_stowed=false`. `EquipCounter` не увеличивается (сеть видит возврат по `handItemId`).
- `RefreshNow`/`ToggleStow` при `_helmetSuspended` — no-op. `ApplyNetworkHelmetStart()` — у удалённого: мгновенно скрывает модель в кисти и выключает слой руки без анимации убирания.

### Сеть (`CoopNetwork`, `CoopPlayerNetwork`, `PlayerRig.PlayerNetworkState`)
- `PlayerSyncState`: `int helmetAnimCounter`, `bool helmetAnimating`, `bool helmetTargetOn` (+ `NetworkSerialize`). `CoopPlayerNetwork.CaptureLocalState` заполняет их из `PlayerRig`. `ApplyRemoteState`: при изменении `helmetAnimCounter` и `helmetAnimating` → `_body.PlayHelmetMotion(s.helmetTargetOn, PlayerRig.HelmetAnimSeconds)` + `_hand.ApplyNetworkHelmetStart()`. Повторные снимки с тем же счётчиком не перезапускают анимацию.
- Смена шлема приходит через `equipmentMask` (RefreshEquipmentUI на 0.60 с), возврат предмета — через смену `handItemId` ("" → запомненный id) при неизменном `handEquipCounter`; `ApplyNetworkEquip` в этом случае применяет предмет сразу (без анимации доставания). `PlayerNetworkState`/`CaptureNetworkState`/`ApplyNetworkState` также переносят поля шлема и запускают `_body.PlayHelmetMotion`.

### Тесты
- Новый `PlayerV036_TwoHandHelmetAnim_BusyIgnoreSpam_And_AutoReturnItem_CoopSync`. Обновлены ожидания времени анимации шлема (0.95 с) в `Survival_Equipment_...`, `Storm...` (рад. шторки/лобовые шторки), `UiV034_...`. Итого **32/32** PlayMode.

---

## 50. Детализированный корпус и колёса броневика из Blender · v0.37-dev

### Blender-генератор (`Tools/Blender/generate_lunar_rover.py`)
- Запуск: `BLENDER_SYSTEM_SCRIPTS=.../5.3/scripts BLENDER_SYSTEM_PYTHON=.../5.3/python /Applications/Blender.app/Contents/MacOS/Blender --background --factory-startup --python Tools/Blender/generate_lunar_rover.py` (на этой машине symlink `/usr/local/bin/blender` не находил ресурсы — используем прямой бинарь с env; в скрипте это не зашито, только команда запуска).
- Координаты: `B(p) = (-p.x, p.y, p.z)` + экспорт `axis_forward='-Z', axis_up='Y', apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL'` → после импорта Unity локальные оси совпадают с осями броневика (X вправо, Y вверх, Z вперёд). Габариты FBX: 5,57×4,23×9,18 м, `Wheel_FL=(-2.12,0.72,2.70)`, `SideDoor=(1.60,2.03,1.00)`, `Body=(0,0,0)`.
- `MB` (MeshBuilder) — bmesh-кубы с Bevel (`bmesh.ops.bevel`, `affect='EDGES'`), цилиндры, сферы, торы; 12 материалов (`RoverArmor`, `RoverArmorDark`, `RoverArmorLight`, `RoverSteel`, `RoverBolt`, `RoverChassisDark`, `RoverRubber`, `RoverGlass`, `RoverHeadlight`, `RoverAccent`, `RoverHazard`, `RoverTail`).
- Иерархия FBX: корень `LunarRover_Exterior` → `Body` (`Hull_Armor`, `Hull_ArmorDark`, `Hull_ArmorLight`, `Hull_Steel`, `Hull_ChassisDark`, `Hull_Bolts`, `Hull_Accent`, `Hull_Hazard`, `Hull_Glass`, `Hull_Headlights`, `Hull_TailLights`), `Wheel_FL/FR/RL/RR` (`*_Tire`, `*_Tread`, `*_Rim`, `*_Bolts`, `*_Hub`, `*_Accent`), `SideDoor` (`SideDoor_*`), `Shutter_0..5` (`Shutter_i_*`), `Step1..3` (`Step*_Plate/Grip/Nose/Frame`), `Suspension_FL/FR/RL/RR` (`*_Arms/Shock/Steel`). Экспорт: `Assets/Models/Vehicle/LunarRover_Exterior.fbx`.
- Габариты/компоновка повторяют `VanRig`: ширина кузова `±1.625` (+0.25 м), колёса `|x|=2.12`, `z=2.70/-2.55`, радиус 0.72, ширина 0.52; арки `cx=±2.14, cy=0.74, R=0.94, widthX=1.08`, 7 сегментов; дверной проём z 0.17…1.83; колёсная база 5.25 м; 6 боковых окон с ширинами 1.88/2.63/2.58/1.51/1.26/2.58 и центрами z 2.50/0.125/-2.60/2.685/-0.56/-2.60.

### Editor-скрипт (`Assets/Editor/LunarRoverAssetSetup.cs`)
- `EnsureAssets()` вызывается из `PrototypeSetup.SetupAndTest/BuildWindows/CreateSceneMenu` и пункта меню «Lunar Board/Броневик — импортировать LunarRover_Exterior.fbx и собрать prefab».
- `ModelImporter`: `animationType=None`, `importAnimation/Cameras/Lights=false`, `materialImportMode=ImportStandard`.
- `EnsureMaterials()` создаёт/обновляет `Assets/Models/Vehicle/Materials/Rover*.mat` (URP Lit; `RoverGlass` — URP Unlit Transparent). `ResolveMatName`: точное совпадение → самый длинный префикс (важно: `RoverArmorDark`/`RoverArmorLight` не мапятся в `RoverArmor`).
- `PrefabUtility.SaveAsPrefabAsset` → `Assets/Resources/Prototype/Vehicle/LunarRover_Exterior.prefab`; `LogModelInfo()` печатает `LUNAR_ROVER_MODEL_INFO` (габариты/узлы/материалы) и `LUNAR_ROVER_ASSETS_OK`.

### Рантайм-привязка (`Assets/Scripts/LunarVan/LunarRoverExteriorBinder.cs`, `VanRig`)
- `VanRig`: поле `_visual`, свойство `Exterior`, вызов `BindExteriorModel()` в `Create()` после `SyncStairs()` (чтобы корень ступеней уже стоял на броневике).
- `LunarRoverExteriorBinder.Bind(van, visual, wheels, sideDoor, stepRoots, windows)`:
  - инстанс `Resources.Load<GameObject>("Prototype/Vehicle/LunarRover_Exterior")` в `Visual` (`localPosition=0`);
  - `Wheel_FL/FR/RL/RR` → `_wheels[0..3]` (нулевые локальные координаты, слой Van); старые дочерние примитивы скрываются `HideExistingChildren` (корень/пивот/подвеска не трогаются);
  - `SideDoor` → `_sideDoor` (нулевые локальные координаты; старые Door* скрыты);
  - `Shutter_0..5` → `ArmorWindow.Shutter` (нулевые локальные координаты; слой Window; `BoxCollider`-триггер на корне шторки и скрипт `ArmorWindow` сохранены);
  - `Step1/2/3` → `_stepRoots[0..2]` (нулевые локальные координаты; слой Step; `BoxCollider` на корне ступени сохранён);
  - `Suspension_*` из FBX деактивируются (в игре работают родные динамические рычаги/амортизаторы/кольца);
  - старые внешние примитивы кузова (список префиксов `LegacyPrefixes`: Roof, LeftRoofRail/RightRoofRail, LeftLower/RightLower, ArmorL/ArmorRFront/ArmorRRear/ArmorSeam, AccentL/RFront/RRear, TrimL/RFront/RRear, SillL/RFront/RRear, HeaderL/RFront/RRear, Pillar, SideWeld, SeamV, Rear, Tail, Nose, Bumper, TowHook, Winch, Grille, HeadlightL/HeadlightR/HeadlightRing/HeadlightGuard, FrontMarker, Windshield, MirrorLeftHousing/MirrorRightHousing/MirrorArm/MirrorBrace, ShutterHood, Fender_, Nozzle, Exhaust, OrbitalPack, AntennaMast/AntennaTip) деактивируются; `MirrorScreen0..2`, `HeadlightBeam*` (свет), `Dashboard`, `DriverSeat`, `PassengerSeat`, `Workbench`, `Generator`, `FusePanel`, `UpperCabinet*`, `CeilingLight*`, `Suspension`, `ArmorWindow_*`, `FrontArmorShutter` остаются активными.
  - `ModelLocalBounds` считается по локальным границам мешей всех привязанных узлов через `visual.worldToLocalMatrix * r.transform.localToWorldMatrix` (не зависит от поворота броневика на рельефе), `BoundMeshRenderers`, `HiddenLegacyVisuals`.
- Если `Resources/Prototype/Vehicle/LunarRover_Exterior` отсутствует — биндер не ломает игру, остаются исходные примитивы.
- `PrototypeSetup.BuildWindows` и `BuildWindows` теперь выставляют `PlayerSettings.productName = "Lunar Board"` (исправлен сброс на LunarVan), `ProjectSettings.asset` — `productName: Lunar Board`.

### Тест
- `VanV037_BlenderExteriorFBX_SwappedMeshes_PreservesPhysicsDoorStairsShuttersInterior_AndNetwork`: проверяет FBX-файл и Resources-prefab, габариты/рендереры/скрытые примитивы, 4 колеса в исходных пивотах, дверь/3 ступени/6 шторок в исходных узлах с коллайдерами-триггерами, `Rigidbody`/5 коллайдеров/`VanInteriorTrigger`/интерьер/28 элементов подвески/12 материалов, реальное открытие двери и трапа, подъём шторки и лобовых шторок, герметичность/сетевой снимок. Итого **33/33** PlayMode.

---

## 51. Голова и причёска без шлема · v0.38-dev

### `PlayerBody.cs`
- `_headRoot` и `_bareHeadRoot` больше никогда не выключаются: `Build` → `_headRoot.gameObject.SetActive(true)`; `ApplyEquipment` → `_headRoot.SetActive(true)`, `_bareHeadRoot.SetActive(true)`, `_helmetRoot.SetActive(_eqHelmet)`.
- `RefreshCustomizationVisual`: причёска `on = !_eqHelmet && i == hs` (под шлемом все `_hairVariants` выключены — скрывается только причёска); борода/тактический визор `beard = (fs == 1 || fs == 3)`, `visor = (fs == 2 || fs == 3)` — активны по профилю всегда (включая шлем; внутри непрозрачного шлема не видны). Гражданская одежда по-прежнему только без куртки.
- `ApplyHeadRendererMode()`: проходит по `_headRoot.GetComponentsInChildren<Renderer>(true)` и ставит `shadowCastingMode = _firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On`, `receiveShadows = true`. Вызывается из `ApplyEquipment` и `SetFirstPerson`. `SetFirstPerson(true)` (локальный игрок, 1-е лицо) → голова не перекрывает камеру, но её тень остаётся; `SetFirstPerson(false)` (удалённые игроки, превью, свободный обзор) → рендереры `On` и голова видна.
- Свойства: `HeadRootActive`, `HeadVisibleToOthers` (`HeadRootActive && !_firstPerson`), `HeadRenderersShadowsOnly`, `HeadRenderersVisibleOn`, `HeadHidden` (`_firstPerson && HeadRootActive`), `BareHeadVisualActive` (голова/лицо включены, в т.ч. под шлемом), `HairVisualActive` (выбранная причёска активна; под шлемом false).
- Все прежние вызовы `SetFirstPerson` (PlayerRig локальный, CoopPlayerNetwork удалённый, CharacterCustomizationPanel превью) работают без изменений сигнатуры.

### Тесты
- Новый `CharacterV038_HeadAndHairAlwaysActiveWithoutHelmet_LocalFirstPersonUsesShadowsOnly`. Обновлены ожидания: `Inventory_Cursor_Preview_Stairs_Body_Mirrors_And_SteeringArms` (HeadRoot активен, `HeadRenderersShadowsOnly`, `HeadHidden`), `Survival_Equipment_Oxygen_Filter_And_Crystals` (превью: под шлемом `BareHeadVisualActive && !HairVisualActive`, без шлема `BareHeadVisualActive && HairVisualActive`), `CharacterV026_...` (под шлемом голова/лицо/визор включены, скрыта только причёска). Итого **34/34** PlayMode.

---

## 52. Клавиша F для кресел и плавный накат · v0.39-dev

### `GameSettings.cs`
- `public static bool SimSeatPressed` — тестовое нажатие F.
- `public static bool SeatPressed()` — `SimSeatPressed || Keyboard.current.fKey.wasPressedThisFrame` (физическая F, не зависит от переназначения `GameAction.Interact`).
- `ActionLabel(GameAction.Interact)` → «Взаимодействие (E)».

### `PlayerRig.cs`
- `UpdateInVan` (пассажир seated): `aimedCockpit = Van.FindAimedCockpitButton(_camera, 4f)`; если кнопка под прицелом — `CockpitInteractiveButton.Press()` по ЛКМ **или** `GameSettings.Pressed(GameAction.Interact)` (E), игрок остаётся на кресле; иначе подсказка «F — встать с кресла пассажира · Q — радио · H — шлем»; выход — `if (GameSettings.SeatPressed()) { _passengerSeated=false; _vanLocal=(0.55,VanFloor,1.35); }`.
- `HandleVanInteractable`: `DriverSeat` — подсказка `[F] Сесть за руль`, вход по `GameSettings.SeatPressed()`; `PassengerSeat` — `[F] Сесть в кресло`, вход по F, тост «…F — встать.». E (`pressed`) для этих кейсов игнорируется. `nearDriver` fallback — `[F] Сесть за руль`, вход по F.
- `UpdateDriving`: выход `if (GameSettings.SeatPressed()) ExitDriving();` (E больше не выходит). Для кнопок приборки: `if (aimedCockpit != null) { click = LMB.wasPressedThisFrame; interactE = GameSettings.Pressed(GameAction.Interact); if (click || interactE) aimedCockpit.Press(); }` — E/ЛКМ только нажимают кнопки/тумблеры/монитор и не высаживают; иначе `UI.ShowPrompt(World.DrivingPrompt(this))`.
- `ExitDriving`: `exitSpeed = Van.SpeedMps`; `Van.InputEnabled = false`; если `exitSpeed > 0.8f` → `Van.BeginCoast()`, иначе `Van.SetParked(true)`.

### `VanRig.cs` / `WorldBootstrap.cs`
- `VanRig`: поля `_coasting`, `public bool Coasting`; `BeginCoast()` — `SetParked(false)` (без гашения `linearVelocity`), `_coasting=true`, `InputEnabled=false`, сброс `_throttle/_steer/_handbrake`. `SetParked()` сбрасывает `_coasting`. В `Update`: при `_coasting` авто-парковка откладывается, пока `SpeedMps > 0.35f`; затем `_coasting=false` и `SetParked(true)`. `FixedUpdate` при этом продолжает работать (гравитация/подвеска/накат `brake=5200`), давая плавное замедление.
- `WorldBootstrap.DrivingPrompt`: все упоминания выхода из-за руля заменены на `F` («Выйдите из-за руля (F)…», «M — орбитальная карта и запуск · F — выйти из-за руля в салон», «F — выйти из-за руля · мышь — осмотреться…»).
- `TutorialManager`/`ContextHintManager` не содержали E для кресел (только верстак/энергоприёмник/щиток) — не менялись.

### Тесты
- Новый `VanV039_SeatKeysF_DriverPassenger_NoEExit_CockpitE_Coasting_AndSync`; обновлены `Van_Door_Steps_SeamlessEntry_CameraMovement_And_Drive` (коастинг), `VanV017_...` (F/подсказки), `CockpitV021_...` (пассажир по F). Хелпер `SetSeatPressed(bool)`, сброс `SimSeatPressed` в `TearDown`. Итого **35/35** PlayMode.

---

## 53. Инверсия мыши в креслах, накат, поза руки и единый боббинг · v0.40-dev

### `GameSettings.cs`
- `SimMouseDelta` — тестовая дельта мыши за кадр (0 — реальная мышь).
- `ReadMouseDelta()` — `SimMouseDelta` или `Mouse.current.delta.ReadValue()`; единая точка чтения мыши для пешего режима, салона, водительского и пассажирского кресел.
- `MouseLookPitchDelta(rawDeltaY)` = `(InvertMouse ? 1f : -1f) * rawDeltaY * MouseSensitivity`; `MouseLookYawDelta(rawDeltaX)` = `rawDeltaX * MouseSensitivity`. Все камеры используют один и тот же знак инверсии.

### `PlayerRig.cs`
- `UpdateOnFoot`: `_pitch = Clamp(_pitch + MouseLookPitchDelta(md.y))`, yaw через `MouseLookYawDelta`; камера `LookRotation(_lookForward, up) * Euler(-_pitch, 0, 0)` (эталонное поведение сохранено).
- Салон/пассажирское кресло (`UpdateInVan`): те же `ReadMouseDelta()`/`MouseLook*`, камера с `Euler(-_pitch...)` — ось Y совпадает с пешим режимом.
- Водитель (`UpdateDriving`): `_driveYaw += MouseLookYawDelta(md.x)`, `_drivePitch += MouseLookPitchDelta(md.y)`; камера `Euler(7 - _drivePitch, _driveYaw, 0)`. Исправлен знак: ранее кресло использовало противоположный знак `InvertMouse` относительно пешего режима.
- `ExitDriving`: при `exitSpeed > 0.15f` → `Van.BeginCoast()`, иначе `Van.SetParked(true)`.

### `VanRig.cs`
- `BeginCoast()` (v0.39): `SetParked(false)` без гашения `linearVelocity`, `_coasting = true`, `InputEnabled = false`, педали/ручник/руль в 0; в `FixedUpdate` тяга отсутствует (`_throttle = 0` → `motorTorque = 0`), работает штатный накат `brake = 5200`.
- `Update`: при `_coasting` авто-парковка откладывается, пока `SpeedMps > 0.12f` (v0.40, было 0.35), затем `SetParked(true)`.

### `HandItemVisualizer.cs` и `AnimatorAssetSetup.cs`
- `ModelBasePosition = Vector3.zero`: модель предмета жёстко в `RightHandSocket`, `localPosition = Vector3.zero`, `localRotation = identity` всегда (в т.ч. при боббинге/инерции/использовании).
- `UpdateLocalVisual` считает `_usePitch/_useYaw/_useRoll`, `bobPitch = Sin(_bobPhase) * 1.8° * MoveBlend`, `bobRoll = Abs(Cos(_bobPhase)) * 1.2° * MoveBlend`; сумма `_armPitch/_armYaw/_armRoll` = боб + `SwayEuler` + удар.
- `LateUpdate` после `Animator` применяет `Quaternion.Euler(_armPitch, _armYaw, _armRoll)` к `_body.RightArm.localRotation` (и лёгкий доворот `_body.RightElbow`), кроме фаз доставания/шлема. `UpdateRemoteVisual` задаёт только удар на плечо.
- `AnimatorAssetSetup`: `HoldHandTarget = (0.25, 1.44, 0.67)` (было `(0.22, 1.50, 0.69)`), `HoldItemDirection = (-0.07, 0.20, 0.98)` (было `(-0.08, 0.28, 0.96)`) — рука с резаком ниже и правее.

### Тесты
- Новый `PlayerV040_MouseInvertSeats_Coasting_NoHandBobOnItem_LowHoldPose`; обновлён `PlayerV022_Animator_BlendTree_HandItems_Landing_And_Network` (модель с нулевым смещением, боббинг/Sway/удар на плече, модель следует за кистью). Хелпер `GameSettings.SimMouseDelta`, сброс в `TearDown`. Итого **36/36** PlayMode.

- Скриншот v0.40: `docs/screenshots/v040_fp_hold_low.png` — рука с резаком в нижней правой части кадра 1-го лица.

---

## 54. Кликабельный UI, Drag & Drop, обучение с Enter и Windows x64 · v0.41-dev

### `GameUI.cs` / `UiWidgets.cs` / `PlayerRig.cs`
- `GameUI.Instance`, `GameUI.IsAnyUIOpen` (InventoryOpen || NoteOpen || MapOpen || CraftOpen || PauseMenu.Instance.IsOpen), `GameUI.ApplyCursorState(bool free)` (free → None + visible; иначе Locked + скрыт).
- `PlayerRig.Update` в начале кадра вызывает `GameUI.ApplyCursorState(GameUI.IsAnyUIOpen)`; обзор в салоне/за рулём проверяет `!GameUI.IsAnyUIOpen`. `SetInventoryOpen` открывает курсор строго `ApplyCursorState(true)`, закрывает — только если `!IsAnyUIOpen`. Аналогично `CraftingSystem`/`PauseMenu`.
- Причина бага кликов: последний элемент `UI_Canvas` — прозрачный полноэкранный `Fade` с `raycastTarget = true` — перехватывал все рейкасты поверх инвентаря/записки/карты. Теперь `Fade.raycastTarget = false` и `Fade.enabled = alpha > 0.001f`; `TransparentHit` также применён к Crosshair, PromptPanel, ToastPanel, StormPanel и HUD-слотам быстрого доступа.
- `UiWidgets.EnsureEventSystem()`: находит/создаёт EventSystem, отключает несовместимые BaseInputModule, гарантирует включённый `InputSystemUIInputModule` с `actionsAsset` (при необходимости `AssignDefaultActions()`), `sendNavigationEvents = false`.
- `BuildInventory` подключает к основным/быстрым/экипировочным ячейкам `UiSlotDrag`; `BeginSlotDrag/MoveSlotDrag/EndSlotDrag/DropSlot` + `SlotDragGhost` (CanvasGroup blocksRaycasts=false).
- `UiSlotDrag.cs`: `BeginAction/DragAction/EndAction/DropAction` (IBeginDragHandler/IDragHandler/IEndDragHandler/IDropHandler).
- `Inventory.cs`: `SwapMainSlots(a,b)`, `SwapQuickSlots(a,b)`, `SwapQuickWithMain(q,m)`.

### `TutorialManager.cs` / `GameSettings.cs`
- Кнопка `NextButton`: «ДАЛЕЕ [ENTER]» → на последнем шаге «ГОТОВО [ENTER]»; `SkipButton`: «ПРОПУСТИТЬ [F1]»; подсказка «Enter / N — далее · F1 — пропустить…».
- `GameSettings.SimTutorialNextPressed`, `GameSettings.TutorialNextPressed()` = Enter / NumpadEnter / N (`wasPressedThisFrame`). В `TutorialManager.Update`: F1 → `SkipTutorial()`, иначе если `!GameUI.IsAnyUIOpen && TutorialNextPressed()` → `NextStep()`. Управление персонажем/камерой не блокируется.
- `CompleteTutorial` ставит `IsTutorialCompleted = true`, сохраняет через `AutoSave.SaveNow("tutorial", false)`; если AutoSave недоступен — резервно `SaveSystem.Save(CreateSaveData())` с `saveReason = "tutorial"`.

### `PrototypeSetup.cs` (BuildWindows)
- `BuildVersion = "v0.41-dev"`; zip `Builds/LunarVan_Windows_x64_v0.41-dev.zip`.
- `CleanWindowsBuildFolder(outDir)` перед сборкой (сохраняет `README_WINDOWS.txt`), `RemoveBackupFolders(outDir)` после (`*BackUpThisFolder*`).
- Архитектура: `string winPlatform = BuildPipeline.GetBuildTargetName(BuildTarget.StandaloneWindows64)` (Win64), `EditorUserBuildSettings.SetPlatformSettings(winPlatform, "Architecture", "x64")` + совместимо `"Standalone"`; бэкенд `ScriptingImplementation.Mono2x`; `SwitchActiveBuildTarget` до настройки архитектуры; лог `BUILD_ARCH ... architectureAfter=x64 backend=Mono2x`; `BuildPlayer` с `BuildTarget.StandaloneWindows64`; после сборки `ZipFile.CreateFromDirectory(outDir, zipPath, Optimal, false)`.
- Проверено `file`: `LunarVan.exe` и `UnityPlayer.dll` — PE32+ x86-64.

### Тесты
- Новый `PlayerV041_InventoryClicks_Raycast_EventSystem_DragDrop_TutorialEnter`; хелпер `SetTutorialNext`, сброс `SimTutorialNextPressed` в `TearDown`. Итого **37/37** PlayMode.
- Скриншот: `docs/screenshots/v041_tutorial_enter_button.png`.

---

## 55. Ретро-универсал: новая геометрия LunarRover_Exterior.fbx · v0.42-dev

### `Tools/Blender/generate_lunar_rover.py`
- `MB.torus(..., arc_start, arc_end)` — поддержка дуг (полутороиды арок) с закрытыми торцами; `MB.box` с Bevel 0.04–0.085 для крупных чистых панелей.
- Кузов: длинный капот (`hull.box((0,1.90,4.08),(2.34,0.14,1.52),rot=(7,0,0))`), кремово-оливковая крыша (`rot=(-2.6,0,0)`), скошенное лобовое стекло `WS_ROT=-29.9°` (центр `(0, 2.66, 3.00)`), наклонная багажная дверь `rot=(10,0,0)`, D-стойки, тёмный низ, янтарная полоса + светлый кант вдоль бортов.
- Перед: носовая панель, широкая решётка (хром-рамка 1.28×0.46, тёмная вставка, 5 ламелей), 4 круглые фары (`head.cyl` + `steel.torus`), янтарные повторители, хром-бампер.
- Колёса: `wr.torus(0.57, 0.22)` + плечевые `wr.torus(±0.175, 0.60, 0.10)` + `wr.cyl(0.68, 0.36)`; 28 ламелей протектора `wd.box(lp radius 0.752, (0.095,0.036,0.150), bevel 0.018)`; диск `wm.cyl(0.405,0.32)`, ступица `wy.cyl(0.155,0.46)`, янтарное кольцо `wc.torus(0.345,0.020)`.
- Арки: `hull.torus(cx=±2.14, y=0.74, major 0.88, minor 0.06, scaleX 7.5, arc -100..100)` + тёмная ниша `chassis.torus(0.815,0.070,scaleX 2.1)` + тонкий кант `trim.torus(±2.585, major 0.88, minor 0.018, arc -40..40)`. Болтов и weld-капель нет.
- Крыша: багажник-корзина `RACK_Y=3.62..3.84`, дуги/стойки/ламели, 2 плоских ящика `hull_l.box` с тёмными ремнями и янтарными замками, антенна до y≈4.19.
- Материалы (Blender `MAT` + `LunarRoverAssetSetup.EnsureMaterials`): `RoverArmor (0.30,0.43,0.41) matte`, `RoverArmorDark (0.055,0.08,0.08)`, `RoverArmorLight (0.62,0.64,0.56)`, `RoverSteel`, `RoverBolt`, `RoverChassisDark`, `RoverRubber`, `RoverGlass`, `RoverHeadlight` (warm emission 1.9/1.22/0.62), `RoverAccent (0.90,0.40,0.09)`, `RoverHazard`, `RoverTail`.
- `SideDoor` в новых материалах/фасках (янтарная полоса, хром-ручка); `Shutter_0..5` — 4 группы (Armor/Light/Hazard/Trim), без болтов; лестница и подвеска без изменений контракта.

### `VanRig.cs` / `LunarRoverExteriorBinder.cs`
- `BuildArmorWindow`: окна 0/3 под скошенную A-стойку — `(-1, z=2.20, width=1.28)` и `(1, z=2.38, width=0.84)`; удалены декоративные `HousingBolt/FrameBolt/FrameWeldTop`. В `BuildFrontArmorShutter` удалены `WeldTop/WeldBottom`.
- Binder после привязки наклоняет `van.FrontShutter.transform`: `localPosition=(0, 2.66, 3.00)`, `localRotation=Euler(-29.9, 0, 0)`; логика/коллайдер/анимация не меняются.
- Тест `VanV037_...` проходит: bounds `(5.20, 4.43, 9.46)`, 73 активных меша, 12 материалов, missing=0; PlayMode 37/37; Windows-сборка v0.42-dev (x64, 184 769 168 байт, zip 65 027 428 байт).

---

## 56. Ретро-кабина из Blender: торпеда, руль, ЭЛТ-корпус · v0.43-dev

### `Tools/Blender/generate_lunar_cockpit.py` → `Assets/Models/Vehicle/LunarRover_Cockpit.fbx`
- Запуск установленным Blender в фоне: `Blender --background --python Tools/Blender/generate_lunar_cockpit.py` (с `BLENDER_SYSTEM_SCRIPTS/PYTHON` для 5.3), экспорт `apply_unit_scale=True`, `apply_scale_options="FBX_SCALE_ALL"`, `axis_forward="-Z"`, `axis_up="Y"`.
- Узлы в локальном нуле: `DashBody` (координаты Visual), `DashPanelFrame`, `ConsoleFrame`, `CrtHousing` (координаты DashboardPanel/CenterConsolePanel), `SteeringWheel` (координаты пивота руля). 30 мешей, 8 материалов.
- Материалы: `CockpitMetalDark`, `CockpitMetalMid`, `CockpitPlasticBeige`, `CockpitPlasticOlive`, `CockpitSteel`, `CockpitRubber`, `CockpitAmberGlow`, `CockpitAmberDim`.
- `DashBody`: нижняя торпеда 2.92×0.38×0.64 (y≈1.985, z≈2.985), пластиковая накладка 2.88×0.088×0.62, боковые вентиляционные решётки (±1.24, 2.02, 2.61..2.66), верхняя решётка обдува, нижняя консоль-тумба (0.45, 1.64), массивная рулевая колонка (box 0.185×0.185×0.86, rot 20°, центр (-0.68,1.90,3.08)) + бежевый кожух (-0.68,2.032,2.732).
- `DashPanelFrame`: задняя плита 1.10×0.31, объёмная рамка-ниша с отверстием 0.935×0.215, боковые щёки и козырёк (y≈0.43) с янтарной лампой, 3D-рамки тумблеров (x=0.205/0.375), безель+янтарное кольцо Гейгера (x=-0.21), янтарный контур шкалы заряда.
- `ConsoleFrame`: рамка с отверстием 0.808×0.209, пять оливковых подиумов и стальных 3D-рамок под кнопки (x=-0.30…0.30, y=0.025), янтарная линия под рядом.
- `CrtHousing`: маска (0.435×0.335×0.085) вокруг экрана RadarMonitor (экран в координатах DashboardPanel — центр (0.025,0.194,-0.1275), 0.253×0.190), безель с отверстием 0.280×0.220, ступенчатая пузатая задняя часть (3 короба + горловина cyl 0.07), вентиляционные прорези, визор с янтарной лампой, боковые захваты.
- `SteeringWheel`: тор `major 0.230, minor 0.034` (совпадает с точками хвата IK), 3 спицы (3/9/6 ч), бежевая ступица 0.082, тёмная/стальная накладка, янтарное кольцо (z=-0.062 к водителю), хром-накладки.

### `LunarCockpitAssetSetup.cs` / `LunarCockpitBinder.cs` / `VanRig.cs`
- `EnsureAssets()`: импорт FBX (animation/cameras/lights off), создание/обновление материалов `Cockpit*.mat`, сброс локальных трансформов узлов в ноль, сохранение `Assets/Resources/Prototype/Vehicle/LunarRover_Cockpit.prefab`; вызывается из `SetupAndTest`/`BuildWindows`/`CreateSceneMenu`.
- `VanRig`: поле `_centerConsoleRoot` (запоминается в `BuildCockpitConsole`), свойства `CenterConsoleRoot`, `Cockpit`; `BindCockpitModel()` вызывается в `Create()` после `BindExteriorModel()` и вызывает `LunarCockpitBinder.Bind(this, _visual, _dashboardRoot, _centerConsoleRoot, _steeringWheel, _radarScreen.MonitorRoot)`.
- Binder: узлы прикрепляются в локальный ноль к Visual/DashboardPanel/CenterConsolePanel/pivot SteeringWheel; скрываются только визуальные старые объекты (`Dashboard`, `DashTop`, `DashAmbient`, `DashPanelR`, `RadioBox`, `RadioDisplay`, `GloveBox`, `DashBracketL/R`, `ConsoleBracketL/R`, `SteeringColumn`, `PanelPlate`, `PanelAccent`, `ConsolePlate`, `ConsoleAccent`, `Rim/Spoke0-2/Hub`, `Cabinet/BackCover/Bezel/ScreenRecess/Hood/BracketL/R/Vent0-3/ChinLed`). Все `CockpitInteractiveButton`, `VanInteriorInteractable`, LED/стрелки, `Screen` + RenderTexture 200×150, `CompassArrow`, `RadarStatus`, `CockpitButton_RadarPower` и коллайдеры остаются активными.
- Скриншоты: `docs/screenshots/v043_cockpit_driver.png`, `v043_cockpit_full.png`, `v043_cockpit_dash.png`, `v043_cockpit_wheel.png`.

### Тесты
- Новый `CockpitV043_BlenderCockpitFBX_SwappedVisuals_KeepsAllInteractives`; PlayMode **38/38**; Windows-сборка v0.43-dev (185 353 816 байт, zip 65 116 349 байт).

---

## 57. Ретро-модули салона из Blender · v0.44-dev

### `Tools/Blender/generate_lunar_interior.py` → `Assets/Models/Vehicle/Interior/*.fbx`
- Запуск установленным Blender в фоне; экспорт `apply_unit_scale=True`, `apply_scale_options="FBX_SCALE_ALL"`.
- `Workbench.fbx` (10 мешей, локальные оси существующего корня `Workbench`, scale -1/.82/1 наследуется): металлическая тумба, 3 ящика, жёлто-чёрная окантовка, столешница, терминал с тёплым экраном `InteriorScreenWarm`, клавиатура, инструменты, тиски, шарнирная лампа, кабели.
- `CrystalReactor.fbx` (12 мешей, оси `CrystalEnergyReceiver`, rot Y=90): цоколь, корпус, кабели, медные катушки, стеклянная капсула (`InteriorGlass`) вокруг живого `CrystalCore`, зажимы, манометр со стрелкой/янтарными рисками, мини-экран.
- `DynamoCrank.fbx` (12 мешей): настенный блок + дочерний пивот `CrankHandle` (геометрия вокруг локального нуля, ось X): корпус, 2 шестерёнки, вольтметр, клеммы; рукоятка — ступица, рычаг, грибок.
- `CassetteDeck.fbx` (13 мешей): корпус, тёплая шкала радио с рисками/стрелкой, динамик, кассета с катушками, 5 клавиш, ручки, дочерний пивот `CassetteDoor` (hinge local `(0.166,-0.080,-0.050)`, закрытие/открытие поворотом вокруг Z).
- `FuseBox.fbx` (11 мешей, оси `FuseDiagnosticsPanel`, front -X): ящик, решётчатая дверца (рамка/прутья/петли/рукоятка), 4 керамических предохранителя в клипсах, тумблеры, янтарные/красные индикаторы, тёплый мини-экран.
- `PilotSeat.fbx` (7 мешей, оси `DriverSeat`/`PassengerSeat`): рама/полозья/рычаг, подушка (верх local +0.12 = высота 1.40), ребристая обшивка спинки/подушки, валики, подголовник с направляющими, ремень, жёлтая бирка.
- Материалы `InteriorMetalDark/MetalMid/Steel/PlasticBeige/PlasticOlive/Rubber/Copper/Glass/ScreenWarm/AmberGlow/AmberDim/HazardYellow/SeatVinyl/SeatRib/DialDark/Red` (16).

### `LunarInteriorAssetSetup.cs` / `LunarInteriorBinder.cs` / `LunarInteriorAnimator.cs` / `VanRig.cs`
- `EnsureAssets()`: импорт FBX (без анимации/камер/света), материалы `Interior*.mat`, сохранение `Assets/Resources/Prototype/Interior/{Workbench,CrystalReactor,DynamoCrank,CassetteDeck,FuseBox,PilotSeat}.prefab`; локальные трансформы узлов НЕ сбрасываются (сохраняются пивоты `CrankHandle`/`CassetteDoor`). Вызывается из `SetupAndTest`/`BuildWindows`/`CreateSceneMenu`.
- `LunarInteriorBinder.Bind(van, _visual)` вызывается из `VanRig.BindInteriorModules()` в `Create()` после `BindCockpitModel()`. Models: Workbench/CrystalReactor/FuseBox встраиваются в существующие корни; PilotSeat — в оба кресла (имя экземпляра `PilotChairModel`, чтобы не было лишних «Seat»); CassetteDeck/DynamoCrank — новые настенные корни под Visual в `(-1.52,1.70,0.55)` и `(-1.52,1.66,1.40)`.
- Скрываются только старые визуальные дети (108): у верстака сохраняются `WorkbenchLight` и `CraftSpark`, у генератора — `CrystalCore` и `GeneratorLight`, у щитка — `FuseLed`, у кресел — корни с коллайдерами/`VanInteriorInteractable`. Все `CockpitInteractiveButton`, E-интерактив, коллайдеры, LED/стрелки и сеть не меняются.
- `LunarInteriorAnimator`: `CassetteDoor` плавно открывается на 68° при `Van.RadioStation != 0`; `CrankHandle` вращается вокруг X при удержании E/ЛКМ и движении мыши, когда игрок в салоне смотрит на `DynamoCrankRoot`; `SpinCrank(deg)` для тестов.
- `VanRig`: свойства `InteriorModules`, `CassetteDeckRoot`, `DynamoCrankRoot`, `CrankHandle`, `RadioStation`.

### Тесты и сборка
- `InteriorV044_BlenderModules_SwappedVisuals_PreservesInteractions_Layout_And_CrankCassette`, PlayMode **39/39**, скриншоты `docs/screenshots/v044_workbench.png`, `v044_generator_fuse.png`, `v044_cassette_dynamo.png`, `v044_pilot_seats.png`.
- Windows v0.44-dev (x64, Mono2x): 186 731 792 байт, zip 65 331 188 байт.

---

## 58. Стилизованные ретро-sci-fi ассеты окружения из Blender · v0.45-dev

### `Tools/Blender/generate_lunar_environment.py` → `Assets/Models/Environment/*.fbx`
- Запуск установленным Blender в фоне; экспорт `apply_unit_scale=True`, `apply_scale_options="FBX_SCALE_ALL"`, плоские фасетки (`mesh_smooth_type="FACE"`), начало координат на грунте (y=0), XZ по центру; `PostTerminal` лицом в -X, `LootCrate` лицом в -Z.
- `AlienTree_01.fbx` (7 мешей, h≈5.6 м): `Trunk` (комель с 3 корнями-контрфорсами + 5 сужающихся гранёных сегментов S-изгиба + узлы-утолщения), `Branch_A/B`, `Canopy_A` (4 фасетчатых эллипсоида-«кристалла»), `Canopy_B` (3 боковых), `Glow_A` (3 октаэдра-почки), `Glow_B` (2 почки + полоса светящейся коры).
- `AlienTree_02.fbx` (7 мешей, h≈4.9 м): скрученный двойным изгибом ствол, ветви, `Canopy_A` (3 зонтичные плоские линзы-парасоли), `Canopy_B` (2 свисающих пучка), `Glow_A/B` (свисающие почки + полоса коры).
- `CrystalVein_Cluster.fbx` (6 мешей, плоские дети корня): `RockBase` (5 сросшихся гранёных валунов), `Core` (гексагональная призма с остриём; локальное начало в центре, мировая высота 0.5…4.2), `Shard_0..3` (призмы с остриём; собственное начало в центре, локальный масштаб 1 → BoxCollider 1×1×1 при отколе корректен, основания утоплены в породу).
- `RoadBeacon.fbx` (13 мешей, h≈3.3 м): `Base` (бетонный восьмигранник), `Tripod` (3 ноги-трубы + раскосы), `FootPads`, `Hazard` (жёлтый пояс), `Body` (оранжевый корпус-бак), `BodyTrim` (воротники/бурт/шейка), `Handle`, `Panel` + `Gauge` (передняя панель с индикатором), `Lamp` (светящийся фонарь — прямой ребёнок корня), `LampCage`, `Antenna`, `AntennaTip` (красный Emission-октаэдр).
- `PostTerminal.fbx` (16 мешей, h≈2.3 м): `Base`, `Bolts`, `Pedestal`, `Body` (янтарная эмаль с фасками), `BodyTrim` (поясок/углы), `Roof` (крыша с козырьком), `FrontPanel`, `Display` (бирюзовый Emission) + `DisplayLines`, `Slot` + `SlotLed`, `Buttons`, `Stamp`, `SideVent`, `Antenna`, `AntennaTip`.
- `LootCrate.fbx` (7 мешей, h≈0.7 м): `Body` (оранжевый корпус), `Lid` (бежевая крышка), `Trim` (каркас/салазки/углы/ручки/стяжки), `Latch` (замки и ручка), `Hazard`, `Label`, `Glow` (янтарный индикатор).
- Палитра `MAT_SPECS`: 24 материала `Env*` (EnvTreeBark/CanopyA/CanopyB/GlowA/GlowB, EnvCrystalCyan/Violet/Magenta/Amber, EnvRockDark/RockMid, EnvMetalRust/Dark/Steel, EnvOrangeEnamel/OrangeDark/HazardYellow, EnvLampAmber/Cyan/Red, EnvPlasticBeige/Concrete/Rubber/ScreenDark).

### `Assets/Editor/LunarEnvironmentAssetSetup.cs`
- `EnsureAssets()` (вызывается в `CreateSceneMenu`/`SetupAndTest`/`BuildWindows`): импорт 6 FBX (animation/cameras/lights/blendShapes off, ImportStandard), создание/обновление материалов `Env*` через URP Lit (`_EMISSION` для светящихся) с `enableInstancing = true` в `Assets/Resources/Prototype/Environment/Materials/Env*.mat`, ремап материалов рендереров по имени и сохранение префабов `Assets/Resources/Prototype/Environment/{AlienTree_01,AlienTree_02,CrystalVein_Cluster,RoadBeacon,PostTerminal,LootCrate}.prefab` (корень — FBX-узел модели, пивоты узлов сохраняются). Логи: `LUNAR_ENV_MODEL_OK`, `LUNAR_ENV_ASSETS_OK`.

### `Assets/Scripts/LunarVan/WorldBootstrap.EnvironmentModels.cs` (partial `WorldBootstrap`)
- Хук в `BuildExpedition`: `ResetEnvironmentModelStats()` в начале, `BuildEnvironmentModels()` после `BuildWorldDressing()` и до `BuildWorldOptimizations()`; `AttachVein()` вызывает `SwapCrystalVeinModel(frame, ref core, ref rockBase, segments)` ДО `CrystalVein.Initialize`.
- Помощники: `EnvPrefab`/`EnvMat` (Resources-кэш `Prototype/Environment[/Materials]/`), `ActiveVisualRenderers`, `TryVisualBounds`, `BoundsInLocal`, `FitModelToBounds(model, targetWorld)` (равномерный масштаб по высоте + совмещение центров габаритов), `RemapEnvMaterials(model, map)` (замена по имени материала Env*, «самый длинный ключ»), `SpawnEnvModel` (слой `Layers.Prop`), `HideDirectVisuals` (скрывает прямых детей с рендерерами, оставляя свет/маркеры), `SetEnvironmentLod` (LOD0 — все рендереры модели, LOD1 — 2–3 основных, пороги 0.20/0.025, `fadeMode=None`; безопасно при уже существующем `LODGroup`), `CopyPulse` (перенос параметров `PulseGlow` на новую лампу).
- `BindEnvTree(root, "AlienTree_01|02")`: `Flora_Tree_*` (чередование 01/02), `ForestTree_*` (чередование), `Landmark_GiantTree_*` (02); материалы ствола/крон/свечения берутся из старых узлов (`Trunk`/`TrunkMesh`/`Trunk0`, `CanopyA/B`, `GlowBulb/B`, `Detail0`) → набор материалов шага 3 не растёт; `DecorTag.DetailChildNames = {"Glow_B","Branch_B"}`; LOD1 = Trunk/Canopy_A/Canopy_B.
- `SwapCrystalVeinModel`: подбирает `EnvCrystalCyan/Violet/Magenta/Amber` по имени/цвету материала старого ядра, `EnvRockDark` для породы; скрывает старые `core`/`rockBase`/`segments` (имена `CrystalCore`, `Shard0`, `Mound`, `Detail*`, `GrottoShard` остаются), заменяет `segments` на `Shard_0..3` (сортировка по имени; откол идёт с конца — сначала `Shard_3`), `DetailChildNames = []` (осколки не скрываются как детали), обновляет существующий `LODGroup` (LOD1 = RockBase/Core); если LODGroup ещё нет — его добавит вызывающий код / `BuildWorldOptimizations`.
- `BindEnvDressCrystal`: `DressCrystal_*` → визуал `CrystalVein_Cluster` (кристалл и порода — материалы старой друзы из палитры шага 3), LOD1 = RockBase/Core/Shard_0, деталь `Shard_3`.
- `BindEnvDressBeacon` (`RoadBeacon_*`): корпус `EnvOrangeEnamel` — ассет, остальные материалы — из старых `Base/Post/Cap/Head/Hazard/Lamp`; `WarmBeaconLight`/коллайдер не тронуты; LOD1 = Body/Lamp/Tripod; детали `AntennaTip`, `Panel`.
- `BindEnvIndustrialBeacon` (`IndustrialBeacon_*`): тёмный металл/ржавчина и цвет лампы из старых `Pole/Brace/Lamp`, `PulseGlow` переносится на новую `Lamp`, `BeaconLight` сохранён.
- `BindEnvRoadsideBeacon` (`Beacon_*` с `BeaconBody`): новая модель становится `BeaconBody` (прямой ребёнок `Lamp` с `PulseGlow`, цвет лампы — материал старой), старый корпус переименован в `LegacyBeaconBody` и скрыт, `DustMound`/`BeaconLight` сохранены; вешки `Post`/`Band`/`Reflector` не тронуты.
- `BindEnvPostTerminal` (`Mailbox_i/Postbox`): модель `PostTerminalModel` в локальном нуле `Postbox` (лицо -X), материалы — старые (`Body`/`Pedestal`/`Base`/`Display`/`Stamp`/`AntennaTip`), старые части скрыты; `MailboxMarker`, `Pos`, письма не меняются.
- `BindEnvDebrisCrate` (`SideDebris_*/Crate`) и `BindEnvSideLootCrate` (`WorldPickup.Go.Visual` при `SideLoot && Id != "crystal"`): модель `LootCrateModel`; в обломках материалы ремапятся на палитру шага 3, у бокового лута — ассеты `Env*`; для `polymer` (без старого меша) используются базовые габариты 0.62×0.62×0.62.
- Публичная статистика: `EnvModelBoundCount`, `EnvModelTreeCount`, `EnvModelCrystalCount`, `EnvModelBeaconCount`, `EnvModelTerminalCount`, `EnvModelCrateCount`, `EnvModelLegacyHiddenCount`, `EnvModelRendererCount`; лог `Environment models (v0.45)`.

### Тесты и сборка
- `EnvV045_BlenderEnvironmentAssets_SwappedSpawners_Instancing_Quality_And_GameplayIntact`: 6 FBX/префабов/24 материала `Env*` с `enableInstancing`, ключевые узлы, статистика (`bound=572`: деревья 134, кристаллы 242, маячки 104, почтоматы 9, ящики 83), образцы каждого спавнера (новая модель активна, старые примитивы скрыты, DecorTag/LODGroup/коллайдеры/свет/PulseGlow на месте), все 4 пресета качества (коллайдеры/жилы/геймплей/Static неизменны), откол реального `Shard_3` (Rigidbody + BoxCollider + CrystalShardPickup), скриншоты `Logs/v045_*.png` → `docs/screenshots/v045_*.png`. PlayMode **40/40**.
- Windows v0.45-dev (x64, Mono2x): 187 830 944 байт, zip 65 818 987 байт (`LunarVan_Windows_x64_v0.45-dev.zip`).

---

## 59. Стабильные тени: один Directional Light, дальность 150–260 м, 4 каскада Stable Fit, Bias · v0.46-dev

### Причина бага
- `SunLight` создавался дочерним `_skyRoot`, а `_skyRoot` каждый кадр медленно вращается (`RotateAround(Planet.Center, Vector3.up, 0.008f * dt)`), уводя угол солнца и тени.
- В URP-ассетах/пресетах `ShadowDistance` был 28/58/95/150 м, каскадов на Низком/Среднем 1–2, `cascade4Split`/`cascadeBorder` не настраивались, `Depth Bias` в `PC_RPAsset` — 0.1, `Normal Bias` — 0.5. При повороте камеры каскадная карта теней перестраивалась, и граница тени от гор сдвигалась/обрезалась у игрока.

### `WorldBootstrap.cs` (`BuildSky`, `EnsureSingleMainDirectionalLight`, `Update`)
- Новый статичный контейнер `_lightingRoot` («Lighting», дочерний мира, локальный ноль/identity) — не вращается вместе с `_skyRoot`.
- `SunLight` и `SunDisc` перенесены в `Lighting`; `Earthshine` (`_fillLight`) тоже в `Lighting`, `shadows = None`; угол солнца фиксируется в `_sunBaseRotation` и принудительно восстанавливается в `Update`, если отличается.
- `EnsureSingleMainDirectionalLight()` (вызывается в конце `BuildSky`): `SunLight` — единственный Directional с тенями (`LightShadows.Soft`), `Earthshine` без теней; все прочие Directional Light (включая неактивные) отключаются и удаляются (`Object.Destroy`), счётчик `DuplicateDirectionalLightsRemoved`; лог `Directional lights: main=SunLight ... duplicatesRemoved=N`.

### `GameSettings.cs` / `EnvironmentQuality.cs`
- Константы: `ShadowCascadeCount = 4`, `ShadowCascade4Split = (0.10, 0.25, 0.50)`, `ShadowCascadeBorder = 0.15`, `ShadowDepthBias = 1.2`, `ShadowNormalBias = 1.0`.
- `EnvQualityProfile.ShadowDistance`: Низкое 150, Среднее 185, Высокое 220, Ультра 260; `ShadowCascades = 4` на всех пресетах.
- `GameSettings.ApplyQuality()`: `QualitySettings.shadowDistance`, `shadowCascades = 4`, `shadowProjection = StableFit`; URP-ассет через рефлексию: `shadowDistance`, `shadowCascadeCount = 4`, `cascade4Split`, `cascadeBorder = 0.15`, `shadowDepthBias = 1.2`, `shadowNormalBias = 1.0`, `conservativeEnclosingSphere = true`, `mainLightShadowmapResolution` (512/1024/2048/4096 как раньше).

### Ассеты и ProjectSettings
- `Assets/Settings/PC_RPAsset.asset`: `m_ShadowDistance 220`, `m_ShadowCascadeCount 4`, `m_Cascade4Split {0.1, 0.25, 0.5}`, `m_CascadeBorder 0.15`, `m_ShadowDepthBias 1.2`, `m_ShadowNormalBias 1`, `m_ConservativeEnclosingSphere 1`.
- `Assets/Settings/Mobile_RPAsset.asset`: те же каскады/сплиты/бордер/биасы, `m_ShadowDistance 150`, `m_ConservativeEnclosingSphere 1`.
- `ProjectSettings/QualitySettings.asset`: уровни Mobile/PC — `shadowCascades 4`, `shadowCascade4Split {0.1, 0.25, 0.5}`, `shadowDistance 150/220`, `shadowProjection 1`.

### Тесты и сборка
- Новый `ShadowsV046_SingleSun_FixedAngle_LongShadowDistance_StableCascades_AndBias`; в `GraphicsQuality_...` обновлены ожидания (150/185/220/260 м, 4 каскада). PlayMode **41/41**; скриншот `docs/screenshots/v046_shadows.png`.
- Windows v0.46-dev (x64, Mono2x): 187 832 472 байт, zip 65 820 239 байт (`LunarVan_Windows_x64_v0.46-dev.zip`).

---

## 60. Баланс расхода кислорода: 8 минут на баллон, спринт ×1.25 · v0.47-dev

### `Assets/Scripts/LunarVan/HealthSystem.cs`
- Константы: `O2FullTankSeconds = 480f`; `O2DrainPerSecond = 100f / 480f` (≈0.208333 %/с — полного баллона 100% хватает ровно на 8 минут стоя/в обычной ходьбе вне герметичной кабины); `O2SprintMultiplier = 1.25f`; `O2DrainPerSecondSprint = O2DrainPerSecond * 1.25f` (≈0.260417 %/с → 384 с ≈ 6.4 мин непрерывного бега); `O2ImprovedTankFactor = 0.75f`; `O2DrainPerSecondImproved = O2DrainPerSecond * 0.75f` (≈0.15625 %/с, улучшенный `oxygen_tank` остаётся на 25% экономичнее базового).
- `Tick(dt)`, секция кислорода: `draining = helmet && !cabinSealedForO2` (без изменений: в закрытой герметичной кабине расход 0); при расходе `sprinting = _player.IsSprinting` (реальный бег на Shift: `Mode==OnFoot && _grounded && |_velocity|>4.4`), `rate = (sprinting ? O2DrainPerSecondSprint : O2DrainPerSecond) * (improved ? O2ImprovedTankFactor : 1f)`, `_oxygen = Max(0, _oxygen - rate*dt)`.
- Новые публичные свойства для HUD/тестов: `SprintOxygenDrain` (идёт спринт-расход), `CurrentO2DrainPerSecond` (текущая скорость, %/с; 0 в кабине/без шлема/с пустым баллоном); сбрасываются в `ResetState()`.
- Без изменений: заправка `PlayerRig.TryRefuelFromCrystal()` (+45% за лунный Кристалл, лимит 100%), отображение шкалы/текста HUD (`GameUI.SetOxygen` — `КИСЛОРОД · БАЛЛОН N% · РАСХОД`), отсутствие расхода в закрытой герметичной кабине (включая проверку шторок/бури).

### Тесты и сборка
- Новый `OxygenV047_Balance_8Minutes_SprintMultiplier_RefuelHud_AndSealedCabinIntact`: константы (100/480 %/с, ×1.25, 384 с), детерминированная симуляция `Tick` — стоя 480 с и шагом (3.6 м/с) 480 с до нуля, бег (5.6 м/с) 384 с, заправка кристаллом 30%→75% и шкала/текст HUD, закрытая герметичная кабина (80% не меняется за 1 с, без «РАСХОД»). В `Survival_...` пороги падения O₂ за 0.8/1.35 с приведены к новой скорости. PlayMode **42/42**.
- Windows v0.47-dev (x64, Mono2x): 187 833 496 байт, zip 65 820 996 байт (`LunarVan_Windows_x64_v0.47-dev.zip`).

---

## 61. Вкладка «Разбор» в верстаке: утилизация предметов и техно-хлама · v0.48-dev

### `Assets/Scripts/LunarVan/SalvageRules.cs` (новый)
- `YieldFactor = 0.6f` (50–70%), `ScrapCycle = { "alloy", "wiring", "crystal_dust" }`, `BlockReasonCritical = "Критически важный предмет — разбор запрещён"`.
- `BlockedIds`: `laser_cutter`, `scanner`, `multitool`, `helmet`, `jacket`, `pants`, `shoes`, `o2_pack` (надетые вещи не попадают в список, т.к. лежат в `Inventory.Equipment`; запасные копии в рюкзаке показываются заблокированными).
- `Build(id, name, available, recipes, scrapIndex)`: blocked → запись с причиной; `metal_scrap` → 1 ед. следующего материала цикла (`ScrapCycle[scrapIndex % 3]`); `electronics` → `wiring` ×1; id с рецептом → `ComputeBaseCost` (рекурсивное раскрытие составных ингредиентов до базовых `metal_scrap/crystal/electronics/ice/polymer/planks` с защитой от циклов) → `AllocateYield` (target = `round(total × 0.6)`, распределение пропорционально методом наибольших остатков, канонический порядок выходов); сырьё без рецепта (лёд, кристалл, полимеры, доски…) → `null` (в список не попадает).
- `SalvageEntry` (Id, Name, Available, Blocked, BlockReason, Note, Order, Outputs), `SalvageOutput` (Id, Name, Count). `MaxStackOf(id, recipes)` — стак из рецепта (alloy 20) или 60.

### `CraftingSystem.cs`
- `_recipeById` заполняется в `LoadRecipes()`; в `Initialize` создаётся `_salvageClip = Sfx.GetOne(SfxId.FrontShutter)` (fallback `_craftClip`) и лог «звук разбора … группа SFX»; `StartCraft` сбрасывает `_audio.pitch = 1f`.
- Публичные члены: `SelectedSalvageId`, `SalvagedCount`, `SalvageSoundCount`, `LastSalvagedId`, `LastSalvageOutputs`, `ScrapSalvageCounter`; `BuildSalvageEntries()`, `EnsureSalvageSelection(entries)`, `SelectSalvage(id)`, `CanSalvageSelected(out reason)`, `SalvageSelected()`.
- `SalvageSelected()`: запрет → тост/отказ; занятость сборкой/нет места → отказ; `Inventory.Remove(id, 1)`; выдача выходов через `Inventory.Add(..., MaxStackOf, isResource: true)`; сдвиг цикла металлолома; тост «Разобрано: {предмет} → {материалы ×N}»; `PlaySalvageSound()` через `_audio` (маршрутизирован в `AudioChannel.Sfx` → MainAudioMixer/SFX, клип front_shutter, pitch 0.92–1.02); обновление HUD/рюкзака/окна. `CanReceiveSalvageOutputs` симулирует основные слоты после удаления 1 предмета (учитывает освободившийся слот, дозаполнение стаков и новые стаки).

### `CraftingPanel.cs`
- Вкладки: `КРАФТ` (кнопка `CatalogTabButton`, по умолчанию; `Show()` всегда ставит `_catalogTab = true`) и `РАЗБОР` (кнопка `SalvageTabButton`); старый текст «Рабочий стол» удалён. Контейнер разбора — `_workspaceRoot` (GameObject `SalvageRoot`), `WorkspaceVisible`/`SalvageVisible`.
- `BuildWorkspace()` (вкладка «Разбор»): заголовок «РАЗБОР · УТИЛИЗАЦИЯ ПРЕДМЕТОВ И ТЕХНО-ХЛАМА», подсказка, пустое состояние и пул 16 карточек (`2 × 8`, 490×76): иконка 44, название, «в рюкзаке: N», категория/«НЕЛЬЗЯ РАЗОБРАТЬ · причина», до 4 чипов материалов возврата (иконка 22 + «×N»). Тултипы: `InfoZone` (невидимая зона 490×46 поверх иконки/названия/описания) → `UiTooltipTrigger` предмета; иконки материалов → свои `UiTooltipTrigger` (без наложения зон).
- `RefreshSalvageTab(inv)`: список из `BuildSalvageEntries()`, подсветка выбранной/затемнение заблокированных, заполнение карточек и тултипов; правая панель: большая иконка + тултип, имя, тип («РАЗБОР · ВОЗВРАТ 50–70% БАЗОВЫХ МАТЕРИАЛОВ»/«РАЗБОР · НЕДОСТУПНО»), описание/причина запрета, заголовок «ПОЛУЧИТЕ ПРИ РАЗБОРЕ:» (или «РАЗБОР НЕВОЗМОЖЕН:»), строки материалов (иконка, имя, ×N зелёным), «ПОСЛЕ РАЗБОРА: −1 × предмет», «В рюкзаке: N шт. · заметка», кнопка «РАЗОБРАТЬ» (неактивна при запрете/занятости/нехватке места), статус и цвет.
- `OnCraftClicked()`: на вкладке «Крафт» → `StartCraftSelected()`, на вкладке «Разбор» → `SalvageSelected()`. `_dReqLabel`/`_dResultLabel` переключаются между режимами; на вкладке «Крафт» поведение и подписи прежние.
- Диагностика для тестов: `SalvageCardCount`, `SalvageEntryAt(i)`, `SalvageIconReady(i)`, `SalvageCardName/Desc/CountText(i)`, `SalvageOutputVisible/Text/IconReady(i,k)`, `SalvageItemTooltip(i)`, `SalvageOutputTooltip(i,k)`, `SalvageEmptyVisible`, `SalvageTabLabel`, `CatalogTabLabel`, `CraftButtonText`, `DetailResultText`, `DetailReqLabel`.

### Иконки и тултипы
- `Tools/generate_salvage_icons.py` (чистый Python без PIL, пиксель-арт 32×32 → 128×128 nearest): `Assets/Resources/Prototype/Icons/wiring.png` (три цветных кабеля с разъёмами), `crystal_dust.png` (куча светящейся крошки с искрами).
- `ItemTooltipDatabase`: добавлены `wiring` («Проводка», материал разбора) и `crystal_dust` («Кристальная пыль»); обновлено описание `oxygen_tank` (снижает расход на 25%, ≈0.156%/с).

### Тесты и сборка
- Новый `SalvageV048_WorkbenchSalvageTab_Ui_Yields_50to70_ScrapCycle_Blocking_Sound_AndDefaultTab`: вкладки/«Крафт» по умолчанию/повторное открытие; 16 записей списка (10 скрафченных + лом + электроника + 4 заблокированных); UI карточки ремкомплекта (×5/×1/×1/×1) и тултипы предмета/материала; разбор кнопкой (−1 ремкомплект, +5 металлолома, +1 кристалл, +1 лёд, +1 полимеры = 61.5%, звук front_shutter через SFX); все 10 скрафченных предметов — доля возврата 50–70%, удаление и звук; цикл металлолома alloy → wiring → crystal_dust → alloy, электроника → wiring; запрет laser_cutter/helmet/scanner/multitool (кнопка неактивна, статус красный, предмет остаётся); скриншоты `docs/screenshots/v048_salvage_tab.png`, `v048_salvage_blocked.png`. PlayMode **43/43**.
- Windows v0.48-dev (x64, Mono2x): 187 895 240 байт, zip 65 835 305 байт (`LunarVan_Windows_x64_v0.48-dev.zip`).

---

## 62. Исправления бури и кабины: мягкие частицы + защита салона, монитор заднего вида, полные лобовые шторки, шторка окна двери · v0.49-dev

### Частицы бури (`EnvironmentQuality.cs`)
- `EnsureStormParticleTexture()` — круглая радиальная текстура 48×48 (альфа `d*d*(3-2d)`, `d = 1 - r`): центр 1.0, середина ~0.47, край 0.01, углы 0.
- `CreateStormParticleMaterial(name, lit, tint, additive)`: URP `Particles/Lit`/`Particles/Unlit`, `_BaseMap`/`_MainTex` = текстура, `_Surface=1`, `_Blend` 0/2, `_SrcBlend`/`_DstBlend` SrcAlpha/OneMinusSrcAlpha или One/One, `_SrcBlendAlpha=One`, `_DstBlendAlpha`, `_ZWrite=0`, `_Cull=0`, `_AlphaClip=0`, `_ReceiveFog=1`, `EnableKeyword("_SURFACE_TYPE_TRANSPARENT")`, отключены `_ALPHATEST_ON/_ALPHAPREMULTIPLY_ON/_ALPHAMODULATE_ON`, тег Transparent, `renderQueue = Transparent + 10/20`; Soft Particles: `_SoftParticlesEnabled=1`, Near 0.15 / Far 1.8, `_SoftParticleFadeParams=(near, 1/(far-near),0,0)`, `EnableKeyword("_SOFTPARTICLES_ON")`. Публичные `StormParticleTexture`, `StormDustMaterial`, `StormCloudMaterial`, `StormStreakMaterial`, `StormHeadlightMaterial`, `StormSparkMaterial`, `StormShield`.

### Защита салона (`StormCabinShield.cs`, `VanRig.cs`, `EnvironmentQuality.cs`)
- `VanRig.BuildStormCabinTrigger()` (в `Create` после `BuildInteriorTrigger`): `CabinStormTrigger` (слой 0, `isTrigger`), локальный центр `StormCabinLocalCenter (0, 2.05, −0.35)`, размер `StormCabinLocalSize (3.02, 2.16, 7.20)`, свойство `StormCabinTrigger`. Не входит в маски шагов/рейкастов (слой 0).
- `StormCabinShield.Configure(getter, systems)` + `SyncTrigger()`: на всех 5 слоях бури `trigger.enabled=true`, `inside=Kill`, `outside/enter/exit=Ignore`, `radiusScale=1`, `SetCollider(0, cabinTrigger)`, `collision.collidesWith |= слой`, `collision.enabled=false`. `TriggerModuleConfigured`, `CabinCollider`, `KilledCount`.
- `LateUpdate`: для каждого слоя `GetParticles` → частицы внутри локального объёма салона гасятся (`remainingLifetime=0`, `velocity=0`, `KilledCount++`) → `SetParticles`. `IsInsideCabin(worldPoint)` — для тестов.
- `WorldQualityManager.EnsureStormFx()` создаёт `_stormCabinShield = gameObject.AddComponent<StormCabinShield>()`, `Configure(() => _world?.Van?.StormCabinTrigger, новые 5 систем)`; `UpdateStormFx` каждый кадр вызывает `SyncTrigger()`.

### Ретро-монитор камеры заднего вида (`RearViewMonitor.cs`, `VanRig.cs`)
- `VanRig.BuildVisuals`: удалены `InteriorMirrorHousing` и `InteriorMirrorBracket`.
- `VanRig.BuildMirrors()`: создаёт только 2 боковых зеркала (слоты 1 и 2 массивов `_mirrorCameras/_mirrorTextures/_mirrorScreenMeshes/_mirrorScreenMats`); `SetDrivingView` включает только `i=1..2`.
- `VanRig.BuildRearViewMonitor()` (вызывается в `Create` после `BuildMirrors`): `CabinRearMonitor` под `_visual` в local `(0.08, 3.02, 2.74)` (правый верхний угол над торпедой у козырька), поворот `LookRotation(monitorPos − driverEye)` (экран нормалью −Z к водителю); корпус `Case`, `Bezel`, `ScreenRecess`, `Hood`, `BracketTop`, `BracketSide`, `AccentStripe`; экран `Screen` — меш `BuildMirrorQuadMesh(0.24, 0.135)` (UV по X развёрнуты), материал URP Unlit с RT `256×144 Point`; подпись `RearViewStatus`. Камера `RearViewCamera` — дочерняя корню `VanRig`: local `(0, 2.35, −4.28)`, Euler `(48, 180, 0)`, FOV 92°, near 0.08, far 120, `enabled=false` (ручной `Render`), `cullingMask = ~(1 << Preview)`. Слот 0 зеркальных массивов заполняется монитором (совместимость с тестом v0.14). Визуал на корме: `BackupCameraPod`, `BackupCameraLens`.
- `RearViewMonitor`: `TextureWidth=256`, `TextureHeight=144`, `TargetFps=20`, `IsOn`, `Powered`, `RenderCount`, `RenderFrame()`, `UpdatePower()` — `Powered = Van.Power == null || Van.Power.HasPower`, при потере питания экран гаснет (`_BaseColor` тёмный, подпись «ЗАДНИЙ ВИД · ВЫКЛ») и рендер останавливается, при восстановлении заряда возобновляется. Свойства `VanRig.RearView`, `RearViewMonitorOn`, `RearViewCamera`, `RearViewRenderTexture`, `RearViewMonitorRoot`.

### Лобовые бронешторки (`VanRig.BuildFrontArmorShutter`)
- Створки `LeafL`/`LeafR` центры `±0.74`, плита `ArmorPlate 1.56×1.46×0.06` (перекрытие центра 0.08, боковой запас 0.12, верх/низ 0.07 относительно стёкол 2.80×1.32); рёбра `RibTop/Bottom (±0.60)`, `RibMid (0.15)`, `RibVOuter/Inner (±0.57, 1.36)`, `HazardStripe (−side·0.68, 1.26)`, ламели/скоба/болты (`±0.67/±0.58`) пересчитаны; триггер `3.12×1.56×0.22`. `ClosedLocal=0`, `OpenLocal=(0,0.88,0.03)`, `OpenScale=(1,0.07,1)`, наклон корня `−29.9°` (из binder) сохранены.

### Шторка окна входной двери (`VanRig.BuildDoorArmorWindow`, `ArmorWindow.cs`, `VanRig.cs`, `LunarRoverExteriorBinder.cs`)
- `DoorArmorWindow` — дочерний `_sideDoor` (local `(0.058, 0.13, 0)`), слой Window, `ArmorWindow` индекс 6, `Shutter` с плитой `0.05×1.02×1.50`, рёбрами, полосами, замком, скобой; короб `DoorShutterHousing` c крышкой/полосой; лампа `DoorStateLamp`; триггеры окна `0.20×1.14×1.58` и шторки `0.14×1.02×1.50`; `closedLocal=(0.020,0,0)`, `openLocal=(0.020,0.63,0)`, `ShutterOpenScale=(1,0.16,1)`.
- `ArmorWindow.ShutterOpenScale` (по умолчанию `Vector3.one`), в `Init` масштаб шторки = 1, в `Update` `localScale = Lerp(one, ShutterOpenScale, k)`.
- `VanRig`: `_doorWindow`, свойства `DoorWindow`, `DoorWindowOpen`; `WindowCount = 6 боковых + дверная + лобовая = 8`; `OpenWindowCount`/`WindowRadiationFraction`/`CabinHermetic` включают дверную; `EmergencySealAllWindows()` закрывает и её. E по окну двери работает через общий `PlayerRig.FindAimedWindow()` (слой Window).
- `VehicleNetworkState`: поля `v049Synced`, `doorWindowOpen`; `CaptureVehicleNetworkState` заполняет, `ApplyVehicleNetworkState` применяет (`_doorWindow.SetOpen(state.doorWindowOpen)`) — сеть Radmin VPN и сохранение.
- `LunarRoverExteriorBinder`: при скрытии старых детей `SideDoor` сохраняет `DoorArmorWindow`.
- `HealthSystem`: `radHazard = radEffective > CriticalRadiationThreshold − 0.0005f` (25% и выше — 2 открытые шторки из 8 по-прежнему опасны).

### Тесты и сборка
- Новый `StormCabinV049_SoftStormParticles_CabinShield_RearViewMonitor_FullFrontShutter_AndDoorShutter`; обновлены ожидания `ArmoredWindows...` (доли 2/8, 1/8), `CockpitV024` (8 шторок, 1/8), `VanV037` (8 шторок). PlayMode **44/44**; скриншоты `docs/screenshots/v049_rear_monitor.png`, `v049_front_shutter_closed.png`, `v049_door_shutter_open.png`.
- Windows v0.49-dev (x64, Mono2x): 187 908 384 байт, zip 65 842 304 байта (`LunarVan_Windows_x64_v0.49-dev.zip`).

---

## 63. Коллизии пешего игрока с капотом и колёсами броневика · v0.50-dev

### Слой `WheelBody`
- `RuntimeKit.cs` (`Layers`): `public const int WheelBody = 16;`.
- `PrototypeSetup.SetupLayers`: `SetLayer(layers, Layers.WheelBody, "WheelBody")`; `ProjectSettings/TagManager.asset` — слой 16 `WheelBody`.

### Коллайдер капота/крыльев/бампера (`VanRig.cs`)
- Константы: `VanRig.HoodColliderCenter = (0, 1.45, 4.255)`, `VanRig.HoodColliderSize = (3.68, 1.22, 1.51)`.
- `BuildPhysics`: `BoxCollider hood` (не триггер) с этими центром/размером → `HoodCollider`; габариты сняты с FBX `Body`: x `±1.84`, z `3.50…5.01`, y `0.84…2.06` (низ на уровне бампера/рамы, зазор от шины `z≈3.48`). Корневых `BoxCollider` теперь 6 (прежние 5 + капот).
- Свойства для тестов: `HoodCollider`, `WheelBodyColliders`.

### Коллайдеры шин (`VanRig.BuildWheelBodyColliders`)
- Вызывается в `VanRig.Create` сразу после `BindExteriorModel()` (когда FBX-узлы `Wheel_FL/FR/RL/RR` уже встроены в пивоты `Wheel0..3`).
- Для каждого `_wheels[i]`: узел `bind.WheelModels[i]` (или пивот-запасной) получает `SphereCollider` (`center=0`, `radius = VanRig.WheelBodyRadius = 0.78`, `isTrigger=false`), `RuntimeKit.SetLayer(node, Layers.WheelBody)`; ссылки в `_wheelBodyColliders`.
- `Physics.IgnoreLayerCollision(WheelBody, Player, false)`; `true` для `Van`, `WheelBody`, `Terrain`, `Prop`, `Step`, `Interactable`, `Window`, `Workbench`, `Cockpit`, `Preview`. В конце `Physics.SyncTransforms()`. `WheelCollider`-компоненты не добавляются, `Rigidbody`/подвеска прежние.

### Пеший игрок (`PlayerRig.cs`)
- `MoveMask` и `ObstacleMask` включают `1 << Layers.WheelBody` — `MoveCapsule` (`Physics.CapsuleCast`) упирается в шины и капот.

### Тесты и сборка
- Новый `CollidersV050_HoodAndWheelBody_BlockPlayer_IgnoreVan_AndSuspensionIntact`: слой `WheelBody`, 6 корневых коллайдеров, габариты капота против `BoundsInVanSpace(bind.BodyModel)` (`zmax=5.01`), 4 `SphereCollider` на `Wheel_FL/FR/RL/RR` (радиус 0.78, слой `WheelBody`, дети на том же слое), отсутствие пересечения капота со сферами (локальный зазор > 0), `Physics.GetIgnoreLayerCollision` (Van/Terrain/Step — true, Player — false), луч в каждую шину, капсульный каст в капот в точках `x=-1.25/0/1.25`, реальное движение игрока: остановка перед капотом `local z=5.38` и снаружи передней левой шины `x=-3.20` (`radial=1.15`). В `VanV037` обновлено ожидание 6 корневых `BoxCollider`.
- PlayMode **45/45**; Windows v0.50-dev (x64, Mono2x): 187 908 904 байта, zip 65 842 594 байта (`LunarVan_Windows_x64_v0.50-dev.zip`).

---

## 64. Посадка и камера переднего пассажира · v0.51-dev

### Зеркальные анкоры (`VanRig.cs`)
- `VanRig`: `public static readonly Vector3 DriverSeatAnchorLocalPosition = (-0.68, 2.72, 2.12)`, `DriverSeatLocalPosition = (-0.68, 1.28, 2.05)`, `PassengerSeatLocalPosition = (0.68, 1.28, 2.05)`; свойства `Transform DriverSeatAnchor`, `Transform PassengerSeatAnchor`.
- `BuildVisuals`: `BuildSeat("DriverSeat", DriverSeatLocalPosition, ...)`, `BuildSeat("PassengerSeat", PassengerSeatLocalPosition, ...)` (пассажирское кресло сдвинуто с `x=0.85` на симметричное `x=+0.68`), затем `BuildSeatAnchors()`.
- `BuildSeatAnchors()`: дочерние корню `VanRig` объекты `DriverSeatAnchor` (localPosition — эталон, `localRotation = identity`) и `PassengerSeatAnchor` (`localPosition = (-d.x, d.y, d.z)`, `localRotation = identity`). Оба смотрят строго вперёд; пассажирский анкор ровно по центру кресла пассажира.

### Посадка и камера (`PlayerRig.cs`)
- `SnapPassengerToAnchor()`: `_vanLocal = PassengerSeatAnchor.localPosition − Vector3.up * VanEyeHeight`, сброс скоростей; камера (`transform.position + up * VanEyeHeight`) попадает точно в анкор.
- `SitPassenger()` (вызывается в `HandleVanInteractable` для `PassengerSeat` по `F`): `_passengerSeated = true`, `SnapPassengerToAnchor()`, `_lookForward` = вперёд анкера в плоскости фургона, `_pitch = 0`.
- `UpdateInVan` (`if (_passengerSeated)`): каждый кадр `SnapPassengerToAnchor()`, `transform.position`, `UpdateCameraTransform()`; MouseLook идёт через общие `GameSettings.MouseLookYawDelta/MouseLookPitchDelta` (`InvertMouse` учитывается). Прицел: `Van.FindAimedCockpitButton(_camera, 4f)` (кнопки/тумблеры/радар) и `FindAimedFrontShutter()` (v0.51: лобовые бронешторки — подсказка `FrontShutterPromptText`, `E`/ЛКМ → `FrontArmorShutter.Toggle()`); иначе подсказка `F — встать...`.
- `UpdateCameraTransform()`: `eye = VanEyeHeight` для всех режимов; в режиме пассажира позиция камеры = `PassengerSeatAnchor.position` (иначе `transform.position + up * eye`); rotation = `LookRotation(_lookForward, up) * Euler(-_pitch, 0, 0)` → при посадке `localRotation = identity`.
- Геометрия: `PassengerSeatAnchor (0.68, 2.72, 2.12)`, верх `PilotChairModel` `≈2.323` — зазор до меша кресла `0.397 м` при `nearClipPlane = 0.05`; `PlayerBody` в первом лице (голова скрыта).

### Тесты и сборка
- Новый `PassengerSeatV051_AnchorMirror_CameraForward_NoSeatNearClip_MouseLookReachesConsoleAndFrontShutters`: зеркальные анкоры и центр кресла (`center.x=0.680`), посадка по F, камера в анкоре (<0.002 м), `localRotation = identity` (0.000°), `localForward=(0,0,1)`, зазор кресла `0.397 м`, наведение мышью (SimMouseDelta, с расчётом знака под `InvertMouse=false/true`) на 5 кнопок центральной консоли и лобовые шторки (`x=-0.8/0/+0.8`), E-клаксон и E-переключение шторок с кресла, скриншоты `v051_passenger_seat_view.png`, `v051_passenger_console_aim.png`. В `VanV017`/`InteriorV044` анкоры исключены из проверки «лишних кресел», в `VanV039` взгляд «мимо кнопок» — вверх-назад.
- PlayMode **46/46**; Windows v0.51-dev (x64, Mono2x): 187 910 448 байт, zip 65 844 265 байт (`LunarVan_Windows_x64_v0.51-dev.zip`).

---

## 65. Складная двухсекционная боковая дверь-гармошка · v0.52-dev

### Геометрия и иерархия (`VanRig.cs`)
- `SideDoor` — неподвижный корень проёма `(1.595, 2.03, 1.0)`; старый сдвиг по Z удалён (`_sideDoor.localPosition` больше не меняется).
- `UpperDoorPanel` — дочерняя `SideDoor`, `localPosition = (0, VanRig.DoorTopHingeLocalY, 0) = (0, 1.05, 0)` (верхняя петля у потолка).
- `LowerDoorPanel` — дочерняя `UpperDoorPanel`, `localPosition = (0, -DoorPanelHeight, 0) = (0, -1.04, 0)` (центральная петля).
- Константы: `DoorPanelHeight = 1.04`, `DoorPanelWidth = 1.66`, `DoorPanelThickness = 0.16`, `DoorSplitLocalY = 0.01`, `DoorTopHingeLocalY = 1.05`, `UpperDoorOpenAngle = 88`, `LowerDoorFoldAngle = -170`, `DoorFoldSeconds = 0.95`. Свойства `UpperDoorPanel`, `LowerDoorPanel`, `UpperDoorCollider`, `LowerDoorCollider`, `DoorOpenAmount`, `UpperDoorOpenAngle`, `LowerDoorFoldAngle`.
- `BuildDoorArmorWindow(upper, ...)`: `DoorArmorWindow` — дочерний `UpperDoorPanel` с local `(0.058, 0.13 - 1.05, 0) = (0.058, -0.92, 0)` (в закрытой двери мировая local y = 2.16, как раньше).

### Разрез FBX-двери (`LunarRoverExteriorBinder.cs`)
- `SplitDoorIntoPanels(doorNode, upper, lower)`: для каждого `MeshFilter` узла `SideDoor` вызывается `SplitDoorMesh` — треугольники клиппируются по плоскости `y = VanRig.DoorSplitLocalY` (Сазерленд–Ходжман, сохраняются позиции/нормали/UV/цвета и сабмеши/материалы); верхние куски (`DoorUpper_*`) смещаются на `-DoorTopHingeLocalY`, нижние (`DoorLower_*`) — на `-DoorSplitLocalY`; создаются дочерние меши на слое Van, исходный цельный узел `SideDoor` скрывается. `bind.DoorModel = upper` (нижняя створка — дочерняя, её рендереры входят в обход). Fallback-заглушки `DoorFallbackUpper/Lower` скрываются. `LunarRoverAssetSetup.EnsureAssets`: `mi.isReadable = true` (и `.fbx.meta` `isReadable: 1`) для доступа к вершинам.

### Анимация и коллайдеры
- `VanRig.Update`: `_doorOpen = Mathf.MoveTowards(_doorOpen, SideDoorClosed ? 0 : 1, dt / DoorFoldSeconds); ApplySideDoorFold();`
- `ApplySideDoorFold()`: `k = SmoothStep(0,1,_doorOpen)`; `UpperDoorPanel.localRotation = Quaternion.Euler(0,0,UpperDoorOpenAngle*k)` (+88° наружу/вверх — козырёк); `LowerDoorPanel.localRotation = Quaternion.Euler(0,0,LowerDoorFoldAngle*k)` (−170° относительно верхней, итог −82° — бутерброд в верхней части проёма). Коллайдеры: `BoxCollider` на каждой створке (`center (0.02,-0.52,0)`, `size (0.16,1.04,1.66)`, `isTrigger=false`), в закрытом состоянии смыкаются в плоскости `y=0.01` без щели; `enabled = _doorOpen < 0.8` (открыто — отключены, свободный проход).
- `Teleport`: сброс `_doorOpen=0`, `_sideDoor.localPosition=(1.595,2.03,1.0)`, `ApplySideDoorFold()`.
- Сохранены: `DoorOpenForEntry`, `UpdateStairsAnimation/SyncStairs` (3 ступени), `ToggleDoorFromInside`/кнопка `CockpitButtonId.SideDoor`, `StairsSource` в `AudioChannel.Sfx`, `HealthSystem.DoorClosed` по `SideDoorClosed`, `VehicleNetworkState.sideDoorClosed` (`Capture/Apply` → `TrySetSideDoor`).

### Тесты и сборка
- Новый `SideDoorV052_FoldingTwoPanel_UpperVisorLowerFold_CollidersOpenClosed_StairsSoundHermetic_AndNetwork`; в `VanV037` проверяются створки/разрезанные меши (верх 3/870 вершин, низ 6/1686), в `VanV049` `DoorArmorWindow` привязан к `UpperDoorPanel`.
- PlayMode **47/47**; скриншоты `docs/screenshots/v052_door_folded_visor.png`, `v052_door_closed.png`; Windows v0.52-dev (x64, Mono2x): 188 891 152 байта, zip 66 054 172 байта (`LunarVan_Windows_x64_v0.52-dev.zip`).

---

## 66. Меню паузы: «Начать заново», удаление повтора обучения, VerticalLayoutGroup · v0.53-dev

### `PauseMenu.cs`
- Удалены поле/свойство `ReplayTutorialButton`, метод `ReplayTutorial()` и кнопка «ПОВТОРИТЬ ОБУЧЕНИЕ».
- `PauseButtons` — контейнер `(44, −128)`, `472×346`, `VerticalLayoutGroup` (`spacing=12`, `padding=0`, `childAlignment=UpperCenter`, `childControlWidth/Height=true`, `childForceExpandWidth=true`, `childForceExpandHeight=false`); `MakePauseButton(label, action, fontSize)` добавляет `LayoutElement` (`preferredHeight=minHeight=58`, `preferredWidth=472`, `flexibleWidth=1`).
- Порядок создания (и отображения сверху вниз): `ПРОДОЛЖИТЬ` (Close), `НАЧАТЬ ЗАНОВО` (RestartExpedition), `СОХРАНИТЬ` (SaveNow), `НАСТРОЙКИ` (OpenSettings), `В ГЛАВНОЕ МЕНЮ` (GoMainMenu). Свойства `ButtonsRoot`, `ContinueButton`, `RestartButton`, `SaveButton`, `SettingsButton`, `MainMenuButton`.
- `RestartAllowed => !CoopNetwork.IsCoopActive || CoopNetwork.IsHost`; `RefreshRestartAvailability()` (вызывается в `Open()` и каждый кадр открытой паузы) ставит `_restartButton.interactable = allowed` и серый/обычный цвет текста.
- `RestartExpedition()`: при клиенте в коопе — только обновляет доступность; иначе снимает паузу (`IsOpen=false`, `_settings.Close()`, `_root` off, `Time.timeScale=1`) и вызывает `CoopNetwork.RestartExpeditionAsHost()` (хост в мультиплеере) или `GameSession.RestartExpedition()` (одиночка).

### `SaveSystem.cs` / `GameSession`
- `SaveSystem.Delete(slot)`: удаляет `slot.json`, `.bak`, `.tmp`.
- `GameSession.ResetProgressForRestart()`: `LoadOnStart=false`, `PendingSlot=DefaultSlot`, `Time.timeScale=1`, `SaveSystem.Delete(DefaultSlot)`.
- `GameSession.RestartExpedition()`: `ResetProgressForRestart(); SceneManager.LoadScene("LunarVan_Prototype");`.
- `TutorialManager`: комментарий и текст тоста пропуска обновлены (без упоминания кнопки в паузе); `ReplayTutorial()` остаётся для прямого вызова из кода.

### Мультиплеер (`CoopNetwork.cs`, `CoopSessionNetwork.cs`)
- `CoopNetwork.RestartExpeditionAsHost()` (только `Role==Host && Manager.IsServer`): `World=null; _worldBound=false;` → `Session.RestartExpeditionForAll()` → `GameSession.RestartExpedition()`.
- `CoopSessionNetwork.RestartExpeditionForAll()` (сервер): `_gameStarted=true`, сброс `_last*Json`/таймеров/`_knownTaken/_knownRead`, `_clientReadySent=false`, `NetworkObject.Despawn(true)` для всех старых `CoopPlayerNetwork` (копия списка `CoopNetwork.AllProxies`), `CoopNetwork.ClearProxiesForReload()`, `RestartExpeditionClientRpc()` (`SendTo.NotServer`).
- `CoopSessionNetwork.RestartExpeditionClientRpc()` → `CoopNetwork.PrepareClientForExpeditionRestart()`: `World=null; _worldBound=false; ClearProxies(); GameSession.StartCoopGame()` (клиент грузит свежую сцену; сессия/NetworkManager/DontDestroyOnLoad сохраняются).
- После загрузки `WorldBootstrap.Start → CoopNetwork.BindWorld(newWorld)` заново привязывает мир к `CoopSessionNetwork.BindWorld` (новый `_world != world`), хост спавнит новый прокси, клиенты присылают `ClientReadyServerRpc`.

### Тесты и сборка
- Новый `PauseMenuV053_NoReplay_VerticalOrder_StartOverResetsSession_AndHostOnlyRestart` (порядок/координаты кнопок `0,-70,-140,-210,-280`, одиночный перезапуск, кооп-хост перезапуск `StartHost(7787)` + `StartGameAsHost`, пересоздание прокси/привязка нового мира); в `TutorialV019` — проверка отсутствия кнопки повтора и прямой `TutorialManager.ReplayTutorial()`.
- PlayMode **48/48**; скриншот `docs/screenshots/v053_pause_menu.png`; Windows v0.53-dev (x64, Mono2x): 188 894 224 байта, zip 66 055 675 байт (`LunarVan_Windows_x64_v0.53-dev.zip`).

---

## 67. Кооп-плашка перенесена с игрового HUD в меню паузы · v0.54-dev

### `CoopNetwork.cs`
- `CoopNetworkRunner.Update()` теперь вызывает только `CoopNetwork.TickRuntime()` — без создания `CoopHud`/`CoopHudCanvas`; поля `_hud/_hudTimer` удалены.
- Класс `CoopHud` помечен `[System.Obsolete]` и не инстанциируется (совместимость типов); на игровом HUD нет плашки с IP/игроками/кнопкой копирования.

### `PauseMenu.cs`
- Новые поля/свойства: `_coopPanel`, `_coopStatus`, `_coopCopyFeedback`, `_copyIpButton`; `CoopPanel`, `CoopStatusText`, `CopyIpButton`, `CoopCopyFeedbackText`.
- В `Build()` после списка кнопок: `CoopInfoPanel` (472×140, `(44, −478)`, фон `(0.04,0.07,0.12,0.82)`), заголовок «КООПЕРАТИВНАЯ СЕССИЯ · RADMIN VPN», `CoopStatusText` (15 px), `CoopCopyFeedbackText` (13 px, зелёный), кнопка `СКОПИРОВАТЬ IP` (174×32, `(282, 96)`), скрыт по умолчанию.
- `RefreshCoopPanel()`: `coop = Role == Host || Role == Client`; `_coopPanel.SetActive(coop)`; `_pausePanel.sizeDelta = (560, coop ? 784 : 640)`; в коопе `_coopStatus.text = FormatCoopStatus(role, host? HostIp : JoinAddress, Port, max(1, ConnectedPlayerCount) для хоста, MaxPlayers)`.
- `public static string FormatCoopStatus(CoopRole role, string address, int port, int players, int maxPlayers)` — «КООП · ВЫ ХОСТ/ВЫ КЛИЕНТ · address:port (Radmin VPN)\nИгроков: players/maxPlayers · …».
- `CopyCoopIp()`: `CoopNetwork.CopyHostAddress()` → `_coopCopyFeedback.text = "IP скопирован: " + copied`, `RefreshCoopPanel()`.
- Вызовы: `Build()`, `Open()` (сброс подтверждения), каждый кадр `Update()` при открытой паузе.

### Тесты и сборка
- Новый `CoopPanelV054_HudRemoved_CoopInfoInsidePauseMenu_CopyIpOneClick_SoloHidden`; обновлён `CoopV032` (вместо CoopHud проверяются отсутствие HUD и кооп-блок в паузе с копированием IP).
- PlayMode **49/49**; скриншот `docs/screenshots/v054_pause_coop.png`; Windows v0.54-dev (x64, Mono2x): 188 895 752 байта, zip 66 056 131 байт (`LunarVan_Windows_x64_v0.54-dev.zip`).

---

## 68. Стилизованный персонаж из Blender (StylizedCrewMember.fbx) · v0.55-dev

### `Tools/Blender/generate_stylized_crew.py`
- Запуск: `BLENDER_SYSTEM_SCRIPTS=/Applications/Blender.app/Contents/Resources/5.3/scripts BLENDER_SYSTEM_PYTHON=/Applications/Blender.app/Contents/Resources/5.3/python /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/Blender/generate_stylized_crew.py`.
- Строит части в Unity-осях (`B(x,y,z)=(-x,-z,y)`), материалы `Char*` (20 шт.), части тела/лица/5 причёсок (`Hair0_Cap`, `Hair1_Base` ирокез, `Hair2_Bun`, `Hair3_Back`, `Hair4_Stubble`), `Beard`, `Mustache`, `TacticalVisor`, 4 гражданских комплекта (`Civ0_*` Техник, `Civ1_*` Пилот, `Civ2_*` Инженер, `Civ3_*` Исследователь), скафандр (`Helmet`, `Visor`, `JumpJacket`, `JumpArmL/R`, `JumpL_/R_Thigh/Shin`, `SuitBootL/R`, `Backpack`), пятипалые кисти (`ArmL_Hand`, `ArmR_Hand`). Всего 98 частей, 11 792 вершины, 22 856 треугольников.
- Armature из 12 костей: `Root, Torso, HeadRoot, ArmL, ArmLElbow, ArmR, ArmRElbow, HandSocket, LegL, LegLKnee, LegR, LegRKnee`; у каждой части vertex group (вес 1.0) + Armature-модификатор. Экспорт в `Assets/Models/Character/StylizedCrewMember.fbx` (`apply_unit_scale=True`, `apply_scale_options='FBX_SCALE_ALL'`, `bake_space_transform=False`, `use_mesh_modifiers=False`, `ob.parent=rig`).
- Торы/ремни/воротники строятся методом `torus((x_вперёд, y_вверх, z_вбок), ...)`: первый аргумент — смещение вперёд (в Unity-осях Z), второй — вверх (Y).

### `Assets/Editor/StylizedCrewAssetSetup.cs`
- `EnsureAssets()` вызывается из `PrototypeSetup` (SetupAndTest, создание сцен, BuildWindows). Импортирует FBX, для каждого рендерера запекает вершины в локальные координаты вокруг пивота (`renderer.localToWorldMatrix * v − renderer.transform.position`) с identity-поворотами, сохраняет меши в `Assets/Resources/Prototype/Character/Meshes/*.asset`, материалы `Char*` в `.../Character/Materials/*.mat`, собирает плоский префаб `Assets/Resources/Prototype/Character/StylizedCrewMember.prefab`. Лог: `STYLIZED_CREW_ASSETS_OK parts=98 remapped=141 mats=20 y=[-0.03..2.02]`.

### `PlayerBody.cs` и `CharacterCustomizationPanel.cs` и `MainMenuController.cs`
- `PlayerBody` полностью переписан под FBX-части: `UsingStylizedModel == true`, `UsingStylizedModel` заменяет старые примитивы; сохранены логические пивоты Animator (`Torso`, `ArmL/ArmLElbow/HandSocket`, `ArmR/ArmRElbow`, `LegL/LegLKnee`, `LegR/LegRKnee`, `HeadRoot/BareHead/HairRoot`, `HelmetGroup`), API, 5 слотов экипировки, `RightHandSocket`, кастомизация, сетевой профиль. `Torso` масштабируется `(0.52·f, 0.46, 0.32·f)`, `TorsoVisual` компенсирует масштаб, руки расходятся по X на `±0.35·f`. `BaseTorso/JacketTorso` → `TorsoVisual`, руки/ноги → свои пивоты, лицо/борода/визор → `BareHead`, причёски → `HairRoot`, шлем → `HelmetGroup`, `Civ*`/`Backpack` → корень с масштабом телосложения.
- `CharacterCustomizationPanel`: `PanelBackgroundAlpha = 0.98f`, `BackgroundChild` — дочерний фон панели с `Image.color.a = 0.98f`; `PreviewBody.localRotation = Quaternion.Euler(0, 180, 0)` — превью лицом к камере, вращение мышью через `PreviewModelRoot`/`SetPreviewYaw` сохранено. `Build(..., Action onClosed)` — колбэк закрытия.
- `MainMenuController`: `_mainPanel` и `_leftShade` сохраняются в полях; `OpenCharacter()` скрывает их, `OnCharacterClosed()` возвращает после закрытия окна персонажа.

### Тесты и сборка
- Новый `CrewV055_BlenderStylizedCharacter_FbxRig_EquipmentSlotsAnimator_PreviewFacingCamera_OpaquePanel`; PlayMode **50/50**; скриншоты `docs/screenshots/v055_character_preview.png`, `v055_character_styles.png`, `v055_crew_civilian_remote.png`, `v055_crew_armored_remote.png`; Windows v0.55-dev (x64, Mono2x): 188 522 048 байт, zip 66 254 978 байт (`LunarVan_Windows_x64_v0.55-dev.zip`).

---

## 69. Мягкая микровибрация лазерного резака · v0.56-dev

### `HandItemVisualizer.cs`
- Причина прежней тряски: тик лазерного резака каждые 0.16 с вызывал `PlayUseAnimation()` с замахом `−28°/10°/14°` и сбросом `_useTimer` в 0.36 с — рука прыгала из середины замаха в ноль каждые 0.16 с.
- Новые константы: `MiningVibrationPosAmplitude = 0.0035f` (0.002–0.005 м), `MiningVibrationRotAmplitude = 0.85f` (0.5–1.0°), `MiningVibrationFrequency = 26f`, `LaserUsePitch = -0.9f`, `LaserUseYaw = 0.3f`, `LaserUseRoll = 0.45f` (импульс резака/сканера ~0.9° вместо 28°/10°/14°).
- `UpdateMiningVibration(dt, active)`: плавный блендинг `_miningVibeBlend` (`MoveTowards`, 14/с), фаза `_vibeTime += dt * 26`, три канала позиции и три канала поворота из `Mathf.PerlinNoise` (−1..1, без `Random.insideUnitSphere`), вектор нормализуется при длине > 1 → `MiningVibrationOffset ≤ 0.0035 м`, `MiningVibrationEuler ≤ 0.85°`. Смещение пишется в `ThirdPersonSocket.localPosition` (сокет кисти на `RightHandSocket`), доворот прибавляется к `_armPitch/_armYaw/_armRoll` (плечо `RightArm` + лёгкий доворот локтя в `LateUpdate`). Модель резака остаётся с нулевым локальным смещением/поворотом в сокете. При нулевом блендинге сокет возвращается в `Vector3.zero`.
- Публичное состояние: `MiningVibrationActive`, `MiningVibrationOffset`, `MiningVibrationEuler`, `SetMiningVibration(bool)`.
- `IsLaserKey(key)` (`laser_cutter`/`reinforced_cutter`): `PlayUseAnimation()` и `ApplyUseCounter()` не сбрасывают `_useTimer`, пока импульс активен; в `UpdateLocalVisual`/`UpdateRemoteVisual` для лазеров применяются малые `LaserUse*` вместо 28°/30°. Кирка и прочие инструменты сохраняют полный замах. У напарника вибрация активна в окне 0.28 с после сетевого тика (`_lastUseNetTime`).
- `DestroySocketModel()` и `ApplySocketItem()` сбрасывают вибрацию для не-лазерных предметов.

### `PlayerRig.cs`
- `UpdateMiningTool`: при активной лазерной добыче по жиле (ЛКМ зажата) вызывает `HandItems.SetMiningVibration(true)`; `StopMining()` — `SetMiningVibration(false)`.
- Тряска камеры от резака не применяется (камера трясётся только от бури через `LunarStormManager.CameraShakePos/Euler`), прицел остаётся неподвижным.
- `SetMiningHoldSimulated(bool)` — имитация зажатой ЛКМ для batchmode-тестов (`held = Mouse.leftButton.isPressed || _miningHoldSimulated`).

### Тесты и сборка
- Новый `MiningVibeV056_LaserCutter_MicroVibration_NoChaoticShake_NoCameraShake_AndRemoteSync` (амплитуды, плавность, реальная имитация удержания ЛКМ через `UpdateMiningTool`, отсутствие тряски камеры, затухание в ноль, сетевой напарник; скриншот `docs/screenshots/v056_cutter_micovibration.png`); PlayMode **51/51**; Windows v0.56-dev (x64, Mono2x): 188 526 155 байт, zip 66 256 324 байта (`LunarVan_Windows_x64_v0.56-dev.zip`).

---

## 70. Стена мглы лунной бури 3–5 м (в салоне и снаружи) · v0.57-dev

### `LunarStormManager.cs`
- Константы: `StormFogColorPeak = (0.11, 0.16, 0.24)`, `StormFogDensityPeak = 0.27f` (0.24–0.28), `StormAmbientColor = (0.14, 0.19, 0.28)`, `StormSunColor = (0.52, 0.62, 0.78)`, `StormSunIntensityFactor = 0.10f`, `StormSunIntensityMin/Max = 0.15/0.25`, `StormFogVisibilityOpacity = 0.80f`, `CalmFogDensity = 0.0056f`.
- `FogDensityFor(v)`, `FogColorFor(v, flash)`, `ApplyGlobalFog(v, flash, out density, out color)` — единое глобальное применение `RenderSettings.fog=true`, `ExponentialSquared`, `fogDensity`, `fogColor` (без условий «в салоне/снаружи»). `VisibilityMetersFor(density)` — практическая видимость (80% скрытия): `sqrt(ln(1/(1-0.80)))/density` (пик ≈4.7 м, спокойно ≈227 м).
- Публичные `StormDensity`, `StormFogColor` (текущие применённые значения), `SolarShadowsEnabled`.
- `Tick`: sunIntensity = Lerp(base, Clamp(base * 0.10, 0.15, 0.25), v) * (1 + flash*0.05) ≈ 0.205; ambient → (0.14, 0.19, 0.28); fill → 20%; skyExposure → 0.02; `shadowsOff = v > 0.35`; вызывает `ApplyGlobalFog` и `_world.ApplyStormLighting(..., v, shadowsOff)`. `ResetStorm` возвращает спокойную дымку/свет/тени.

### `WorldBootstrap.cs`, `StormFogDome.cs`, `Resources/Shaders/StormFogDome.shader`
- `ApplyStormLighting(..., float storm01 = 0f, bool disableSunShadows = false)`: `_sunLight.shadows = None/Soft`, `shadowStrength = 0/0.90`; скайбокс: `_Exposure = skyExposure`, `_Tint = Lerp(baseTint, StormFogColorPeak, storm01)`.
- `BuildStormFogDome()` (вызывается из `BuildSky`): сфера `StormFogDome` радиуса 1400 м, материал `LunarVan/StormFogDome` (Queue Geometry+500, ZTest LEqual, ZWrite On, Blend SrcAlpha), рендерер выключен в покое. `FogDome` — публичное свойство.
- `StormFogDome.LateUpdate`: `Alpha = SmoothStep(InverseLerp(0.30, 0.68, StormVisual))`; цвет = `RenderSettings.fogColor`; рендерер включён при `Alpha >= 0.98`; позиция = `PlayerNicknameTag.FindFaceCamera().transform.position`.
- Вспомогательная камера радара (farClip 22 м) купол не видит.

### `EnvironmentQuality.cs`
- Профили: `StormFogDensity = 0.27f` на всех пресетах; `StormVisibilityNow => LunarStormManager.VisibilityMetersFor(RenderSettings.fogDensity)`.
- `UpdateStormFx`: вместо собственной формулы — `LunarStormManager.ApplyGlobalFog(visual01, flash, out _, out _)`.

### `CockpitRadarScreen.cs`
- `Setup`: подписка `RenderPipelineManager.beginCameraRendering/endCameraRendering` (отписка в `OnDestroy`). `OnPipelineBeginCamera`/`OnPipelineEndCamera` срабатывают только для `RadarCamera`: `BeginRadarFogBypass()` сохраняет и отключает туман (`RenderSettings.fog=false`), `EndRadarFogBypass()` восстанавливает и обновляет `FogBypassedInLastRender`/`LastBypassedFogDensity`/`FogBypassRenderCount`.
- `RenderRadarFrame`: страховочные `BeginRadarFogBypass()`/`EndRadarFogBypass()` вокруг `RadarCamera.Render()`. Публичные `IsBypassingFogNow`, `FogBypassRenderCount`.

### Тесты и сборка
- Новый `StormV057_PolarStormFogWall_3to5m_InsideOutside_DarkSkySunShadowsOff_RadarOnlyBypass` (пик/салон/улица/реальный выход из броневика/пиксельный анализ верхней половины кадра/радар/сброс бури); обновлены `StormV015`, `GraphicsQuality_EnvironmentLod`, `MapV029`; PlayMode **52/52**; скриншоты `docs/screenshots/v057_storm_inside.png`, `v057_storm_outside.png`, `v057_storm_exit.png`; Windows v0.57-dev (x64, Mono2x): 188 538 335 байт, zip 66 259 621 байт (`LunarVan_Windows_x64_v0.57-dev.zip`).

---

## 71. Материализация сцен и префабов (редактируемая Hierarchy) · v0.58-dev

### `Assets/Editor/LunarBakeAll.cs`
- Пункт меню `Tools/Lunar Board/Bake All Scenes & Prefabs` (и `Lunar Board/Bake All Scenes & Prefabs`): `BakeAll()` → слои, рецепты → `BakeAllScenesAndPrefabs()` → `ValidateBaked()` → `BAKE_ALL_OK`.
- `BakeAllScenesAndPrefabs()` (вызывается также из `PrototypeSetup.CreateScene()`): `BakeMainMenu()`, `BakeRoverPrefab()`, `BakePlayerPrefab()`, `BakeGameScene()`, `EnsureBuildSettings()`.
- `BakeMainMenu`: новая сцена → `MainMenu` + `MainMenuController.BakeSceneInEditor()` → `EditorSceneManager.SaveScene("Assets/Scenes/MainMenu.unity")`.
- `BakeRoverPrefab`: `LunarRover` + `VanRig.CreateOn(root, null, ..., editorBake: true)` → `PrefabUtility.SaveAsPrefabAsset("Assets/Prefabs/LunarRover.prefab")`.
- `BakePlayerPrefab`: `PlayerRig.BuildPrefabInEditor` → `Assets/Prefabs/Player.prefab`.
- `BakeGameScene`: `WorldBootstrap` (startSeed 1969, planetRadius 2400, routeLength 1800, `materializedScene = true`) → та же точка входа `Start()` через рефлексию в Edit Mode → сохранение `Assets/Scenes/GameScene.unity`.
- `EnsureBuildSettings`: MainMenu → GameScene → LunarVan_Prototype. `ValidateMenu/ValidateGame/ValidatePrefabs/ValidateBuildSettings` пишут отчёт `[LunarBake] VALIDATE ...`.

### Runtime-привязка и Edit-Mode сборка
- `MainMenuController`: `HasMaterializedScene()` (`MenuCanvas`+`MenuCamera`), `BakeSceneInEditor()`, `BindMaterializedScene()` — находит готовые объекты, переподключает кнопки (`WireButton`, `FindDeep`, `FindButton`, `FindText`), «Продолжить» скрывает без сохранения, вызывает `CharacterCustomizationPanel.BindExisting` и `SettingsPanel.BindExisting`; `UsingMaterializedScene = true`. В `BuildBackdrop` камера и свет теперь дочерние корню меню.
- `CharacterCustomizationPanel`: `BindExisting(canvasParent, worldParent, onClose)` — находит `CharacterRoot/CharacterPanel`, `CharacterPreviewStage`, пересоздаёт `RenderTexture`, вызывает `PlayerBody.RebindExisting(true)`, переподключает ник/ползунки (`Slider_<label>`, `Value_<label>`)/цилеры (`Btn_Left_/Btn_Right_<label>`)/кнопки. `SettingsPanel.BindExisting(canvasParent, onClose)` — `SettingsRoot/SettingsPanel/Content`, вкладки `Btn_АУДИО/ГРАФИКА/УПРАВЛЕНИЕ`, `Btn_← НАЗАД`.
- `PlayerBody.RebindExisting(preview)` — восстановление пивотов/списков/материалов-экземпляров/Animator материализованной модели.
- `VanRig.CreateOn` + общий `BuildVanOn` (Create/Editor-запекание); `PlayerRig.BuildPrefabInEditor(parent)` (камера, `PlayerBody`, Health/Footsteps/HandItems/MiningToolFx, `NetworkObject` + `CoopPlayerNetwork`).
- `WorldBootstrap.materializedScene` + `ClearMaterializedSnapshotForRuntime()` в начале `Start()` при Play: снимок GameScene удаляется, мир собирается штатно без дублей. `RuntimeKit.DestroySafe` (DestroyImmediate в Edit Mode).

### Тесты и сборка
- Новый `BakeV058_MaterializedMainMenu_GameScene_Prefabs_BuildSettings_AndNoDuplicateSpawn`; PlayMode **53/53**; скриншоты `docs/screenshots/v058_mainmenu_materialized.png`, `v058_game_scene.png`; Windows v0.58-dev (x64, Mono2x): размеры после сборки.

---

## 72. Графический апгрейд URP: PBR, SSAO, Reflection Probes, объёмный свет, ACES · v0.59-dev

### `LunarGraphicsUpgrade.cs` (Editor)
- `Tools/Lunar Board/Apply Graphics Upgrade` / `ApplyAll()`: `EnsurePbrTextures()` (5 наборов × 4 PNG 1024×1024 в `Assets/Resources/Prototype/PBR/`, импорт NormalMap/линейных масок), `ApplyPbrToMaterialAssets()` (61/97 материалов: `Resources/Prototype/Character/Materials`, `Vehicle`, `Interior`, `Environment`, `Models/Vehicle/Materials`), `ConfigureUrpAssets()` (SSAO sub-ассет `PC_Renderer.asset`: `m_Active=true`, Intensity 0.9, Radius 0.5, DirectLightingStrength 0.32, Downsample=false, Samples=2, BlurQuality=1; `PC_RPAsset.asset`: main shadow 4096, additional 2048, shadowDistance 260, cascades 4, soft shadows, HDR, depth/opaque textures), `EnsureTerrainPbrLayers()` (пересборка Terrain при отсутствии Normal Map). Вызывается из `PrototypeSetup.CreateScene()` и `BuildWindows()`, а также из `LunarBakeAll.BakeAll()`.

### `PbrTextures.cs` и `RuntimeKit.cs`
- `PbrTextures.ProfileFor(key)` / `Apply(m, key)` / `ApplyProfile(m, profile)` — карты из `Resources/Prototype/PBR`: `_BaseMap` (альбедо × цвет-тон × Brightness), `_BumpMap` + `_NORMALMAP`, `_MetallicGlossMap` (R=metallic, A=smoothness) + `_METALLICSPECGLOSSMAP`, `_OcclusionMap` + `_OCCLUSIONMAP`; `_Metallic=1`, `_Smoothness=1` при карте.
- `RuntimeKit.Lit` вызывает `PbrTextures.Apply(m, key)` перед кэшированием; `RuntimeKit.Glass` → URP Lit Transparent (`_Smoothness 0.93`, `_Metallic 0.15`, `_SURFACE_TYPE_TRANSPARENT`, очередь Transparent).

### `LunarTerrainBuilder.cs`
- `LayerSet.Normals/Masks`; `MakeLayerPbr(seed,index,spec,tint,N,out albedo,out normal,out mask)` — бесшовный value-noise fbm, трещины/прожилки, высоты → Normal Map и AO; `CreateLayersAssets` — 1024×1024 ассеты `LunarTex_<Name>{,_Normal,_Mask}.asset`, `TerrainLayer.normalMapTexture`, `normalScale 1.25`, `maskMapTexture`; `CreateLayers` (рантайм-фолбэк) — 512.

### `GraphicsPolish.cs`
- `Initialize(world)`: `BuildVolumetricBeams()` (2 аддитивных цилиндра `VolumetricBeam_0/1` под GraphicsPolish, следуют за `VanRig.Headlights`, шейдер `LunarVan/VolumetricBeam`), `BuildSunGlow()` (`VolumetricSunGlow` квад в направлении солнца, шейдер `LunarVan/VolumetricSunGlow`), `RefreshProbeList()`, `ApplyUrpQuality(tier)`.
- `GraphicsPolish.ApplyUrpQuality(tier)` (static, вызывается из `GameSettings.ApplyQuality`): находит текущий URP-ассет и `m_RendererDataList[0].m_RendererFeatures`, для `ScreenSpaceAmbientOcclusion` вызывает `SetActive` и меняет `m_Settings` (Intensity/Radius/DirectLightingStrength/Downsample/Samples/BlurQuality/…): Ultra 1.0/0.55/4096, High 0.85/0.50/2048, Medium 0.45/0.35/Downsample/1024, Low off/512. Публичные `SsaoActiveNow`, `SsaoIntensityNow`, `SsaoRadiusNow`, `UrpMainShadowResolutionNow`, `ProbeResolutionNow`.
- `CreateProbe(parent,name,localPos,size,boxProjection,interior,intensity,blend)` — ReflectionProbe Realtime/ViaScripting/IndividualFaces, HDR, Box Projection для салона.
- `LateUpdate`: лучи фар и ореол солнца по пресету (High/Ultra полные, Medium 0.35/0.20, Low 0); в бурю приглушение; round-robin обновление одной пробы за тик (`RenderProbe()`), High/Ultra каждые 3 с (128/256), Medium раз в 7 с (64), Low выкл. Публичные `BeamCount`, `BeamIntensityNow`, `SunGlowIntensityNow`, `ProbeCount`, `ProbesEnabledNow`, `ProbeRenderCount`.

### `VanRig.cs`, `WorldBootstrap.cs`, `EnvironmentQuality.cs`, `GameSettings.cs`
- `VanRig.BuildVanOn` → `BuildReflectionProbes()`: `ReflectionProbe_Cabin` (Box Projection 2.75×1.95×5.3, interior) и `ReflectionProbe_Exterior` (18×10×18, Skybox).
- `WorldBootstrap.BuildExpedition`: `ReflectionProbe_StartPad` (46×20×46); `WorldBootstrap.Start`: `gameObject.AddComponent<GraphicsPolish>().Initialize(this)`; `SunLight` property; `ClearMaterializedSnapshotForRuntime` удаляет baked `GraphicsPolish` перед пересборкой.
- `EnvironmentQuality.ApplyPreset`: `SunLight.shadows = Soft/Hard` по `_profile.SoftShadows`; `EnsurePostFx`: добавляет `Tonemapping` (`mode=2` ACES) и `ColorAdjustments` (exposure 0.08, contrast 12, saturation 8, тёплый colorFilter) через рефлексию (`SetVolumeParamEnum`, `SetVolumeParamColor`); поля `_postTonemap`, `_postColor`.
- `GameSettings.ApplyQuality`: `GraphicsPolish.ApplyUrpQuality(QualityIndex)` после настройки URP-свойств.

### Тесты и сборка
- Новый `GraphicsV059_PbrTextures_Materials_Ssao_ReflectionProbes_VolumetricLight_PostFx_AndQualityBinding`; скриншоты `docs/screenshots/v059_graphics_high.png`, `v059_graphics_ultra.png`; PlayMode — 55 тестов (с учётом v0.58); Windows-сборка v0.59-dev в этом проходе не выполнялась (по запросу).

---

## 73. v0.60-dev — детализированная ретро-индустриальная кабина и потолочная панель 4×4 с поручнем (Blender)

### `Tools/Blender/retro_kit.py` — общий конструктор детализированных форм
- `make_mat(name, color, metallic, roughness, emission, alpha, coat)` — Principled-материалы с необязательным свечением/альфой.
- `Part` — накопитель геометрии одного материала с методами `box` (Bevel 2–5 сегментов), `cyl` (скруглённый обод), `sphere`, `torus`, `tube` (Катмулл-Ром + параллельный перенос, провода/поручни/рычаги), `lathe`, `frame_ring` (литая скруглённая рамка), `rounded_plate`, `poly2d`, `icon_bar/dot/ring`.
- `Part.finish()`: сборка меша (зеркалирование Unity→Blender `(-x,y,z)`), согласование нормалей через `bmesh.ops.recalc_face_normals` + разворот каждой связной компоненты наружу по знаку ориентированного объёма, `SUBSURF` (при `subsurf>0`), `WEIGHTED_NORMAL` (keep_sharp) и smooth-затенение; экспорт `export_fbx` (`FBX_SCALE_ALL`, `-Z/Y`, `use_mesh_modifiers=True`).

### `Tools/Blender/generate_lunar_cockpit.py` → `Assets/Models/Vehicle/LunarRover_Cockpit.fbx`
- Узлы-контракты в локальном нуле: `DashBody`, `DashPanelFrame`, `ConsoleFrame`, `CrtHousing`, `SteeringWheel`.
- `DashBody`: торпедо (`DashBody_Metal/Leather/LeatherWarm/PlasticBeige/Chrome/AmberDim…`), кожаная подушка с Subdivision, строчка, дефлекторы `add_eyeball_vent`, дефростеры, радио, бардачок, нижняя консоль, колонка + `add_stalk` (подрулевые рычаги), кожух с Subdivision, провода.
- `DashPanelFrame`: рамка, кожаный козырёк, хром-кант, безели Гейгера/заряда, 2 аналоговых прибора `add_analog_gauge`, пиктограммы тумблеров (`icon_light`), ручки `add_knob`, винты `add_screw`.
- `ConsoleFrame`: литая рамка, пиктограммы-легенды 5 кнопок (`icon_door/seal/reset/boost/horn`), ручки, прорези.
- `CrtHousing`: скруглённая маска, козырёк, панель кнопки питания, вентиляция, ручки, кнопка-часы, пузатый ступенчатый задник, кабели.
- `SteeringWheel`: кожаный обод R=0.230 (64×20), спицы, ступица с эмблемой, кольца; локальные оси XY/Z.

### `Tools/Blender/generate_overhead_panel.py` → `Assets/Models/Vehicle/OverheadShutterPanel.fbx`
- Корень `OverheadShutterPanel`: корпус `Overhead_HousingMetal/Mid` (Subdivision на корпусе), кожаные бруски, строчка, торцевые накладки, поручень (`tube` + кожаная накладка с рёбрами + хром-фланцы), 8 клавиш (гнездо, гало-подсветка янтарь/бирюза, колпачок, пиктограмма, микро-LED), мастер-кнопки со скобами, матрица 4×4 (4 светящихся материала), крепления к крыше, провода, клеммы.

### `Assets/Editor/LunarCockpitAssetSetup.cs`
- `MaterialNames` (25 `Cockpit*`), `EnsureMaterials()` (новые цвета/emission, прозрачный `CockpitGlass`, очистка PBR-карт у `Cockpit*`), `EnsureAssets()`, `EnsureOverheadAssets()`, `UpgradeCockpitAndRebake()` (FBX → prefabs → `LunarBakeAll.BakeRoverPrefab/BakeGameScene`).
- `Assets/Editor/LunarGraphicsUpgrade.cs`: `ProfileByName` возвращает `Profile.None` для `cockpit*` (авторская палитра без PBR-текстур).

### `Assets/Scripts/LunarVan/LunarCockpitBinder.cs`
- `BindOverhead(visual)` — `Resources.Load("Prototype/Vehicle/OverheadShutterPanel")`, локальная позиция (0,3.128,3.030) / поворот (-72,0,0), слой `Van`, без коллайдеров, тёплый `OverheadPanelLight` (Point, 0.95, range 1.7, без теней).
- `HideLegacyCockpitLabels(...)` — скрывает `LabelHeadlights`, `LabelInterior`, `ConsoleTitle` и `Label` у кнопок консоли (пиктограммы встроены в FBX); `HiddenLegacyTextCount`.
- Публичные свойства: `OverheadPanel/OverheadInstance/OverheadRenderers/OverheadApplied/OverheadLocalPosition/OverheadLocalEuler`.

### Тесты и проверка
- `Assets/Tests/PlayMode/CockpitV060Tests.cs` — `CockpitV060_RetroIndustrialBlenderModels_OverheadPanel_PreservesInteractives_AndScreenshots`: ассеты FBX/prefab, материалы и прозрачное стекло, скрытые 3D-подписи, сохранность кнопок/коллайдеров (Raycast клаксона и радара), индикации шторок, RenderTexture радара 200×150 и монитора заднего вида 256×144, сетевого снимка `VehicleNetworkState`, 8 скриншотов `docs/screenshots/v060_*.png`.
- Логи: `[LunarBoard] LUNAR_COCKPIT_ASSETS_OK`, `OVERHEAD_PANEL_ASSETS_OK`, `COCKPIT_V060_UPGRADE_OK`; PlayMode-фильтр `CockpitV060` — Passed.

### Салон и кресла — сглаженные модели 80-х (v0.61, в релизе v0.60.0)
- `Tools/Blender/generate_lunar_interior.py` переписан: суперэллипсоидные пухлые формы, тела вращения, фаски, Weighted Normals, кабели Bezier Curves (конвертация в меши). Сохранены корни, материалы `Interior*`, габариты и пивоты `CrankHandle`/`CassetteDoor`.
- `PilotSeat.fbx` (мягкое анатомическое кресло с прострочкой, валиками, подголовником на стойках, ремнями/пряжкой/катушкой; безопасно для камеры сидящего), `Workbench.fbx` (столешница, тиски, шарнирная лампа, ретро-терминал, инструменты, кабели), `CrystalReactor.fbx` (цилиндр со сферическими торцами, колба с зажимами, медные катушки, манометр, Bezier-кабели), `DynamoCrank.fbx` (+ `CrankHandle` в HUB `(0.245, −0.015, −0.015)`), `CassetteDeck.fbx` (+ `CassetteDoor` в HINGE `(0.166, −0.080, −0.050)`), `FuseBox.fbx` (литой корпус, решётка, предохранители, автоматы, экран, кабели).
- `LunarInteriorAssetSetup.EnsureAssets` переимпортирует FBX, если он новее префаба (`AssetDatabase.ImportAsset(..., ForceUpdate)`), и пересобирает `Assets/Resources/Prototype/Interior/*.prefab`. Тесты `InteriorV044`, `Crafting_Workbench`, `PassengerSeatV051`, `VanV037`, `VanV039` — 5/5 Passed.
- `GameScene.unity`: сохранены изменения салона/кабины параллельной сессии; положение `LunarHauler` возвращено к исходному (`y = 12.814567`).
- Windows v0.60-dev (x64, Mono2x): 325 985 352 байта, zip 126 919 270 байт (`LunarVan_Windows_x64_v0.60-dev.zip`).

### Внешняя модель броневика и колёс — сглаженный ретро-индустриальный экстерьер (v0.62-dev, 26.12.2026)
- `Tools/Blender/generate_lunar_rover.py` переписан: `MB`-аккумулятор геометрии (суперэллипсоидные `blob`, `box` с Bevel, `lathe`, `torus`/арки, `capsule`, Bezier-трубки с конвертацией в меш), `Weighted Normal` при экспорте. Результат: `Assets/Models/Vehicle/LunarRover_Exterior.fbx` — 106 мешей, 195 616 треугольников, 12 материалов `Rover*` (`RoverArmor`, `RoverArmorDark`, `RoverArmorLight`, `RoverSteel`, `RoverBolt`, `RoverChassisDark`, `RoverRubber`, `RoverGlass`, `RoverHeadlight`, `RoverAccent`, `RoverHazard`, `RoverTail`); `Tools/Blender/LunarRover_Exterior.blend` сохранён.
- Кузов: плавный капот с выштамповками; лобовое стекло ~30° (`WS_ROT=-29.9`, центр `WS_CY=2.66, WS_CZ=3.00`) с уплотнителями по периметру, центральной стойкой и дворниками (позиции в плоскости стекла через `ws_pt`); широкие решётка/ламели, 4 круглые фары (рефлекторы, защитные кольца и крестовины), бампер с лебёдкой/проушинами/противотуманками; багажник-корзина с прожекторами/кофрами/канистрами/антенной; корма с запасным колесом на кронштейне, фонарями, лесенкой и камерой; колёса `Wheel_FL/FR/RL/RR` — латексный профиль покрышки, рельефные ламели, диски/ступицы/болты/суппорты; `Suspension_*` с пружинами и амортизаторами.
- Контракт с `LunarRoverExteriorBinder`/`VanRig`/тестами: пивоты колёс `(±2.12, 0.72, 2.70/−2.55)`, `SideDoor` `z 0.17…1.83` / `y 1.00…3.08`, `Shutter_0..5`, `Step1..3` на прежних позициях, кузов `x ±2.60`, `y 0.58…4.21`, `z −4.46…5.01`; `Suspension_*` сохранены.
- `Assets/Editor/LunarRoverAssetSetup.cs`: новый `RebuildExteriorV062` (пункт меню `Lunar Board/Броневик — пересобрать prefab и PBR (v0.62)`): `AssetDatabase.ImportAsset(FbxPath, ForceUpdate)` → `EnsureAssets()` → `AssetDatabase.SaveAssets/Refresh`. `MakeMat` проверяет `pbrPreserve` (`_BaseMap != null`) и не перезаписывает цвета/металличность/глянец/эмиссию существующих PBR-материалов v0.59. Prefab: `Assets/Resources/Prototype/Vehicle/LunarRover_Exterior.prefab` — 106 рендереров, 106 remapped, 12 материалов, `boundsSize=(5.49, 4.30, 9.46)`.
- `PrototypeSetup.BuildVersion = "v0.62-dev"`. Полное перезапекание `LunarBakeAll.BakeAll`: `BAKE_ALL_OK`; `MainMenu.unity` 1 287 858 Б; `GameScene.unity` 75 870 773 Б (23 470 transforms, 16 terrains); `LunarRover.prefab` 4 298 007 Б (1704 transforms, 42 colliders, 5 cameras); `Player.prefab` 362 667 Б (128 transforms). Свежий `LunarHauler.localPosition` в `GameScene.unity` — `(5.424817, 18.070007, 15.454604)`.
- Тесты после запекания: `VanV037` — Passed (`bounds=(5.19, 4.44, 9.46)`, renderers=110, hiddenLegacy=416); `CockpitV060`, `BakeV058`, `InteriorV044`, `PassengerSeatV051` — Passed (5/5). Скриншоты: `docs/screenshots/v062_rover_{front_left,rear_right,wheel,door_open}.png`.
- Windows-билд v0.62-dev не собирался (по просьбе); актуальная сборка — v0.60.0 (zip 126 919 270 Б).

---

## 74. v0.63-dev — финализация кабины и салона: чистые меши, аккуратная торпедо/консоль, без шариков-светодиодов

### `Tools/Blender/retro_kit.py` — исправление `rounded_rect`
- `rounded_rect(w, h, r, seg)` теперь обходит углы последовательно (низ-право → верх-право → верх-лево → низ-лево). Раньше порядок дуг были «крест-накрест» (bow-tie), из-за чего n-gon крышки `rounded_plate`/`frame_ring` отбраковывались Unity как `self-intersecting` и на моделях оставались рваные кромки.
- После исправления перегенерированы `LunarRover_Cockpit.fbx` и `OverheadShutterPanel.fbx`; при импорте в Unity — 0 предупреждений `self-intersecting`. Проверены также 6 FBX салона и `LunarRover_Exterior.fbx` — 0.

### `Tools/Blender/generate_lunar_cockpit.py` — чистая кабина
- Убраны старые «рогатые» кольца/маска ЭЛТ, чёрные щёки, боковые дефлекторы-«глазки»; CRT-корпус оставлен с собственным тёмным безелем; статус-текст радара скрыт в рантайме.
- Консоль (`ConsoleFrame`): цельные слоёные bevel-панели (metal → beige → olive → chrome → rubber) вместо glitch-колец; подложки-«кнопки» под пиктограммами консоли и тумблеров приборки возвращены как цельные rounded_plate; кнопки/ручки/вентиляция посажены на плоскость панели.
- Колонка двух манометров: `GX=0.535`, `GY=±0.057`, `GZ=-0.018`; убрана правая чёрная окантовка-бортик; стекло/ободки не пересекаются кромкой консоли.
- Приборная рамка/козырёк: общая длинная кожаная планка, строчка, хром/янтарь; `p_rubber`-подложки под тумблерами возвращены.
- Дворники экстерьера (`generate_lunar_rover.py`) опущены к нижней кромке стекла; `LunarRover_Exterior.fbx` пересобран.

### `Assets/Scripts/LunarVan/VanRig.cs`, `LunarCockpitBinder.cs`, `LunarCockpitAssetSetup.cs`
- `BuildCockpitConsoleButton`: компактный соосный «пирог» (bezel/ring/cap) без параллакса; LED-шарик скрыт (`ledR.enabled=false`), логика/материалы сохранены. `BuildDashboardToggle`: LED-шарик скрыт. Кнопка питания радара использует тот же билдер.
- `LunarCockpitBinder`: строка `RadarStatus` остаётся активной, но её `Renderer.enabled=false`; для плоских деталей консоли отключены тени (`ConsoleFrame_*`, `_KeyGlow`, `_Ink`, `_AmberDim`, `_Stitch` и др.).
- `LunarCockpitAssetSetup.EnsureAssets`: `AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate)` перед сборкой prefab — исключает сборку из старого кэша FBX.
- `PrototypeSetup.BuildVersion = "v0.63-dev"`.

### Запекание, тесты и релиз
- `LunarBakeAll.BakeAll`: `BAKE_ALL_OK`; обновлены `MainMenu.unity`, `GameScene.unity`, `Assets/Prefabs/LunarRover.prefab`, `Player.prefab`, префабы Vehicle/Interior.
- Тесты: `CockpitV060`, `PassengerSeatV051`, `StormCabinV049`, `InteriorV044`, `VanV037`, `VanV017`, `CockpitV024`, `BakeV058`, `GraphicsV059`, `Crafting_Workbench` — Passed; `VanV039` падает на строке 5436 (`На месте после F фургон припаркован`) — пре-существующая проблема физики/теста, не связанная с v0.63.
- Скриншоты ДО/ПОСЛЕ: `docs/screenshots/v063_compare.html`; актуальные `docs/screenshots/v060_cockpit_{driver,dashboard,console,wheel,crt_radar}.png`, `v060_overhead_panel*.png`.
- Windows-сборка v0.63-dev (x64, Mono2x): `BUILD_WINDOWS_RESULT=Succeeded size=328459592 errors=0`, архив `LunarVan_Windows_x64_v0.63-dev.zip` 127 684 666 Б — GitHub релиз `v0.63.0`.
