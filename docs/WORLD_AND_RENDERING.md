# Мир и рендеринг

2D-мир, стриминг чанков, террейн, свет GPU Radiance Cascades, сущности, карта.

## 1. Данные мира и координаты

- Серверные координаты: `(0,0)` слева-сверху, Y вниз; конвертация — только
  `WorldCoordinateConverter` + `MapManager.WorldHeight`. Клетка —
  `RenderingConstants.CELL_SIZE = 32`, `PIXELS_PER_UNIT = 16`.
- `WorldInitPacket` задаёт имя/размеры мира; рендеринг ждёт
  `MapStorage.IsReady` (после `WorldInitProcessor`).
- Туман — **клиентская презентация**: флаги `clientFog`/`clientFogVisibility`
  из cells.json (только BlackRock/RedRock; серверные конфиги их не затирают).
  Незакопанная порода приходит с реальным типом; никаких per-player «исследованных»
  данных на клиенте нет. Незагруженная клетка (тип 0) — тьма, не «земля»:
  пасс закрывается чёрным в screen-pass.

## 2. Хранилище карты (`MapStorage`)

- `Assets/Scripts/World/Storage/Data/MapStorage.cs` — `IWorldDataStorage` /
  `IWorldPersistence` / batch-интерфейсы; обёртка `WorldLayer<CellType>`
  (`World/Persistence/Layers/Data/WorldLayer.cs`).
- **Файл**: `<persistentDataPath>/<world>.map` + бэкап `<world>.backup.map`;
  заголовок 16 байт (widthChunks, heightChunks, chunkSize, formatVersion=3),
  таблица смещений чанков; кодеки чанков: RLE/V2/Palette/RunLength +
  `WorldChunkIntegrity`.
- **LRU RAM-кэш**: `ResidentChunkCacheCapacity = 2000` чанков
  (`ChunkLRUCache`, грязные от трима защищены). Дисковый flush —
  `DurableMapFlushInterval = 5` с (из `MapManager.Update`).
- Всё когда-либо полученное **персистит между сессиями** — карта является
  памятью игрока, а не кэшем сервера; точечные правки обновляют её.
- Инвалидации: `ChunkLoaded`, `CellChanged`, `RegionChanged`
  (через `MapRegionProcessor` → `SetRegion`; batch-aware).

## 3. Стриминг и запрос регионов

- Клиент запрашивает резидентность **кругом**, не квадратом: `WorldLoadPolicy`
  (`World/Streaming/Contracts/`): `RadiusCells = 64`, `SyncStepCells = 8`,
  `PositionSkewCells = 2` → обязательный радиус 54. Круг рецентрируется, когда
  игрок ушёл от центра на 8 клеток; `TerrainResidencyProbe` ждёт и запрашивает
  только чанки, пересекающие круг (`RequestWorldRegion`).
- Сервер шлёт по квадрату: на входе в мир, смене чанка, респауне, телепорте —
  целое окно 5×5 чанков (32×32 `MapRegionPacket`), плюс роботы в радиусе ~65
  клеток и паки чанков; дальше — точечные 1×1 и батчи осадков.
- За кругом клиент сохраняет полученное; за пределами — держит прошлые данные.
- Смена мира: `MapStorage.PrepareExistingWorldCachesAsync` (скан `.map` и
  бэкапов на Android/iOS) в стартовом пайплайне.

## 4. Террейн

- `TerrainRenderer` (`World/Terrain/Presentation/Rendering/`) —
  `[DefaultExecutionOrder(100)]`; сортировка `-1000`
  (`WorldRenderLayers.TerrainSortingOrder`); door-overlay `500`. Данные клетки
  пакуются GPU-совместимо (`TerrainCellFormat`: тип + анимация + FogData),
  атлас — `Visual/Cells/<CellType>.png` (по серверному
  `CellConfigurationPacket`, texture anchor kinds Cell/World).
- Атрибуты шейдера — источник истины: `Assets/Shaders/Terrain/Rendering/Shader/Terrain.shader`;
  рёбра/туман — `Assets/Shaders/Terrain/Animation/TerrainRockFog.hlsl`
  (расстояние до открытой земли в 1/16 клетки в `FogData`, поиск маски до
  7.75 клеток, шум-кромка, `clientFogVisibility` гасит силуэт).
- Кэши: анимационная скорость валидна для кадра (`FrameOffset=0` валиден);
  geometry-зависимые от камеры вещи — квантованные кэши покрытия (не rebuild
  на каждый кадр камеры/зума).
- `SurfaceRenderer` (`World/Rendering/Surface/`) — поверхность/фон; регистрируется
  через `GameLifetimeScope`, второй экземпляр вручную не создавать.

## 5. Свет (GPU Radiance Cascades)

Пайплайн: `LightingMaterialField`/`GlowField` → `SolveCascade` → `ResolveDirect`
→ `SolveDiffuseBounce` → `CompositeLighting`. Compute —
`Resources/Shaders/Lighting/Pipeline/WorldLighting.compute` (кернелы
`SolveCascade`, `CompositeLighting` валидируются при старте).

- `LightingEngine` — `[DefaultExecutionOrder(200)]`, потребляет **только свежий
  committed frame** от `TerrainRenderer` через `ITerrainLightingExchange`
  (`World/Lighting/Exchange/Contracts/`, реализация `Bootstrap/WorldLighting/`).
  Порядок кадра: Terrain (100) публикует → Lighting (200) решает → ack после
  успеха. Прямых Terrain→Lighting вызовов в коде нет; линтер запрещает
  (правило boundary). Никаких legacy-путей (SDF, raymarch, CPU sweep, readback,
  runtime fallback).
- Плотность поля: целое число текселей на клетку (4/3/2/1), дробные запрещены;
  `LightPixelsPerCell` — степень двойки ≤ `FieldPixelsPerCell` (дефолты 2/2);
  AO — 32 текселя/клетку, пересчёт только после изменения геометрии/настроек.
- Регион/реанкор — `StreamingGovernor`; фиксированный cell-step сдвиг запрещён.
- Динамические источники (роботы, эффекты через `TransientEffectLight` →
  `LightingEngine.SetDynamicLight`) следуют позиции каждый кадр; DDA — только
  в transport-стадиях. Свечение клетки — авторские glow-флаги + эмиссия
  (`TerrainSourceEmission`), не `CellConfigurationPacket.Color`.
- Материал: RGB — альбедо (один diffuse bounce), alpha — физическая занятость;
  Beer–Lambert, прямая радиация, transmission, AO — отдельные величины.

## 6. Слои и сортировки (`WorldRenderLayers`, `RenderingConstants`)

| Порядок | Слой |
|---|---|
| `-1100` | WorldBackground |
| `-1000` | Terrain |
| `-2` | WorldEntity |
| `-1` | TerrainForeground |
| `1` | SurfaceBackdrop |
| `500` | door overlay |
| `600` | BUILDING_ROOF |
| `620/621/622` | HOLOGRAM_FILL/RING/SPRITE (голограмма размещения) |
| `623` | **PLACE_DENY** — оверлей-батч «нельзя поставить» (поверх передней породы) |

Камера — единственная в приложении (Bootstrap); сцены камер не содержат.
`CameraFollow`/`CameraZoomController` инжектят `IInputBlocker` и
`IGameplayCamera`.

## 7. Сущности и интерполяция

- Спавн: `PlayerInfoPacket` (локальный игрок, `BotId`) / `RobotInfoPacket`
  (BotId, PlayerId, ClanId, Skin, Tail, Name) → `IRobotService.UpdateRobotMetadata`.
- Позиции: `RobotPositionPacket` → `IRobotService.UpdateRobotPosition`.
- **Интерполяция** — `RobotMovement` (`Game/Entities/Robots/Movement/`):
  сглаживание per-frame `Lerp(_smoothPosition, _targetPosition, response·dt)`,
  коэффициент отклика `5/с` базовый × MoveSpeed, максимум `18/с`; поворот
  `30/с`. Не «жёсткий телепорт»: конфликтующая позиция догоняет плавно.
- Локальное движение: `PlayerMovementController` (`Game/Player/Movement/Control/`,
  `ILocalPlayer`); серверная позиция — `PlayerServerPositionUpdater`
  (подтверждение 1.5 с, `ResetServerPosition` на смене мира). Сервер шлёт
  коррекции `TeleportPacket` — клиент применяет их без перерасчёта.
- `BuildingManager` — паки из `BuildingPacket/RemoveBuildingPacket` (данные
  для карты и вьюпорта). Массовые сущности рендерит батч-система
  (`WorldEntityBatchRenderer`), не per-entity `Update`.
- Эффекты: `ServerEventPlaybackManager` (`Game/Events/Playback/`) — оба канала
  (visual+audio): визуал очередится при нестабильной презентации и всегда
  доигрывает (телепорт не глотает эффект смерти); маппинг эффект→ассет
  клиентский (Hurt, Death→Explosion, TpIn→Respio, Volcano→6 дымов, …);
  `bombType`-параметр (plasma дефолт, опущен; proton; raz); `PlaceDeny` —
  оверлей 623; аудио-дедуп 40 мс на `(тип, BotId, X, Y)`; мьют в фоне.

## 8. Карта мира и миникарта

- Обе поверхности — на `MapViewportRenderer` (`UI/Map/Rendering/Viewport/`):
  видимые чанки пакуются CPU (`MapGpuChunkPacker`, 16×16 суб-чанки) и
  растеризует `Resources/Shaders/UI/Map/Rendering/WorldMap.compute`
  (`_StartWorld`, `_CellsPerPixel`, `_UseMip`, `_MipLevelCount`).
- **Палитра**: `MapBlockColors` — `Color32[256]` из cells.json (`mapColor`);
  серверный `CellConfigurationPacket.MapColor` — заглушка-фолбэк. Туманные
  типы красятся `FogColor` (#06050a) — карта не выдаёт тип породы.
- Не-резидентные чанки и `Unloaded` — шахматка «нет данных»; mip-пирамида
  (`WorldMapMipSource`) сканирует файл слоя — дальние зумы показывают те же
  цвета. Рефреш миникарты троттлится `MinimapRefreshPolicy` (0.1 с).
- Здания на карте — `WorldMapBuildingLayer` (Painter2D: иконки, телепорт-линии,
  радиусы пушек), тогглы в `WorldMapSidePanel`; метки игрока — файл-спутник
  `{world}.map.marks.json`. Сущности и метки фогом не фильтруются.

## 9. Инпут и игрок

- `PlayerInputHandler` (`Game/Player/Input/Keyboard/`): клавиатура (прямое
  опрашивание + опциональные InputAction), геймпад, тач-очередь. Дефолты
  (`InterfaceSettings`): WASD/стрелки, Space — копать, E — автокопание,
  G — гео, V — лечение, Y/H/F/J — постройки, Shift — поворот на месте,
  LeftAlt — быстрый шаг, Q — MovementAssist (маршрутизация вокруг непроходимой
  клетки при зажатом направлении), L — friendly fire.
- Тач: `TouchGestureTracker` per-finger (тапы мира и пинч — **не** через
  `Pointer.current`); HUD-контролы — `PlayerHUDTouchControls` (стик, Dig/Heal
  hold, Geo/Build, Run; малое отклонение стика — поворот на месте).
- Блок ввода — только `IInputBlocker` (`UI/InputBlockState`).

## 10. Диагностика производительности

- Стоп = кадр ≥ 25 мс и ≥ 1.6× медианы (`FrameBudget`); фоновой монитор
  `[FrameStall]` (фиксированный набор проб), полные прогоны маркеров — только
  по запросу (F1). Файлы — `DiagnosticArtifactPaths` (категории, retention).
- Кэши Unity/VSync/editor overhead — не объяснения дефектов; не маскировать
  капами/прореживанием. GPU-выводы — только через production-путь (реальный
  шейдер, `SV_POSITION`, материалы, текстуры, камера), иначе помечать
  верификацию неполной.
