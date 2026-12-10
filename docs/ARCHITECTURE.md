# Архитектура клиента Kern

Клиент не содержит игровой логики: он рендерит авторитетные данные сервера и
отправляет намерения. Все игровые правила — на сервере.

## 1. Сцены и точка входа

Build-порядок валидирует `BuildSceneOrder` (`Assets/Scripts/Editor/Build/Scenes/`);
имена — `SceneNames` (`Assets/Scripts/Bootstrap/Scenes/Contracts/Names/`,
через asmref входит в `Kern.Contracts`):

1. `Bootstrap.unity` (index 0) — `BootstrapLifetimeScope`, постоянные сервисы.
2. `MainMenu.unity` (index 1) — меню; вход и онбординг — `MenuGate`, оверлей
   поверх документа меню, **не сцена**. Gateway-сцены нет.
3. `MainGame.unity` (index 2) — `GameLifetimeScope`, геймплей.

**Единственный путь перехода** — `BootstrapLifetimeScope.TransitionAsync` /
`TransitionExclusiveAsync` (`Assets/Scripts/Bootstrap/Scenes/Scopes/`):
аддитивная загрузка с `LifetimeScope.EnqueueParent` + регистрация
`SceneTransitionTicket` в контейнере дочернего scope. Тикет — state machine
`Created → Attached → ActivationRequested → StartupReady → PresentationReady`
(+`Failed`), таймаут 30 с (пауза через `SetWaitingForExternalWork` на время
серверных окон и фазы манифеста мира). Дочерний composition root: `Attach`
ровно один раз → `RequestActivation` → `MarkStartupReady` →
`MarkPresentationReady`; неудача — `Fail`, выгрузка кандидата; на таймауте
входа в мир — `HandleServerReconnect()`. Сериализованные `ParentReference` и
поиск сцен по имени запрещены.

Меню остаётся загруженным «слоем спуска», пока `MainGame` грузится; выгрузка
предыдущей сцены — только после presentation-ready тикета. Возврат
(`ReturnToMainMenu`) сначала дисконнектит.

`ApplicationBootstrap` (`Bootstrap/Scenes/Startup/Application/`): конфиг →
`DisplayManager.ApplyInitialSettings` → загрузочный экран → прогрев шейдеров →
`RuntimeAssetPaths.EnsureReadyAsync()` → `TransitionAsync(MainMenu)`.

## 2. DI (VContainer)

- `BootstrapLifetimeScope` — `[DefaultExecutionOrder(-30000)]`, `DontDestroyOnLoad`,
  владелец постоянных сервисов: сериализованные `_applicationCamera`,
  `_connectionManager`, `_networkService`, `_audioSystem`, `_clientConfigManager`,
  `_clientAssetLoader`, `_textureStorageManager`, `_loadingScreen`, FMOD-listener;
  плюс регистрация (`Bootstrap/Scenes/Registration/Application/`):
  `GameTokenStore`, `PersistentAssetCache`, `WebAssetLoader`,
  `AudioBankManifestState`, `ShaderWarmupService`, `ItemRegistry` (как
  `IItemCatalog`), `LocalPlayerState`, `PlayerStatsModel`, процессоры
  `PlayerIdentityProcessor` + `LoadingTipProcessor`, `WorldLoadProgress`,
  `WindowCommandStream`, `GameplayCameraService`, `HDROutputReconciler`.
- `GameLifetimeScope` — игровой scope: `MapStorage`, процессоры пакетов
  (`Registration/Networking/GamePacketProcessorRegistration.cs`),
  `ServerWindowPresenter`, `PacketHandler`, `GameManager`, менеджеры в группах
  `World/Rendering/Audio/UI`, `InputBlockState`, регистрации игрока и UI.
- `MainMenuLifetimeScope` — документ меню, контроллер, `DisplayManager`,
  `UIInputManager`, `WindowPacketProcessor`, `AuthTokenProcessor`,
  `StatusProcessor`, `MenuGate`, `ServerWindowPresenter`, `GatewayWindowProcessor`
  (соединение и окна авторизации), `MainMenuBootstrap`.
- `RegisterManager<T>` — компонент из сериализованной группы
  (`ManagerBinding`, assembly-qualified): `SceneBindings.ResolveTypedBinding<T>`
  + `RegisterComponent`. Поиск по имени, runtime-фолбэки, missing/duplicate
  bindings запрещены. Чистый C# — `Register<T>` (singleton); тикающие —
  `RegisterEntryPoint<T>` (`IStartable`/`ITickable`/`IDisposable`).
- В `Configure` не вызывать `AddComponent` (Awake до инъекции); в
  `Awake/OnEnable/Start` не резолвить контейнер; `[Inject]`/конструктор,
  `IObjectResolver` — только composition roots и фабрики.
- GameObject — только для рендера/transform/физики/UIDocument; остальное —
  обычные C#-классы в контейнере. Сущности в игре — через `ISceneObjectFactory`
  под `Runtime/*`; массовые сущности обновляет один системный тик.

## 3. Старт игры (`GameStartupPipeline`)

`GameBootstrap` (`Bootstrap/Scenes/Startup/Game/`, `IPostStartable`; тикет
присоединяет в конструкторе). Фазы:

1. Активация: `ticket.WaitForActivationAsync()` → активировать авторский
   корень `Services` после DI.
2. Валидация ориентации освещения; `MapStorage.PrepareExistingWorldCachesAsync`
   (постоянные мировые кэши).
3. **Инфраструктура** (`GameInfrastructureStartup`): клиентский конфиг →
   подписки сети → `PacketHandler` → подписки ассетов → подписки Terrain.
   Успех: `HoldInboundPackets()` + `Connect()`.
4. **Презентация** (`GamePresentationStartup`): Terrain, пост-обработка,
   Lighting, Surface; `UIScreen.Bind`; сборка game UI/HUD/инвентаря; валидация
   шейдеров и compute-кернелов (`WorldLighting.compute`: `SolveCascade`,
   `CompositeLighting`). Успех: `ReleaseInboundPackets()`.
5. Ожидание мира: гонка «мир готов» vs «транспорт потерян» →
   `_connection.MarkWorldReady()`. FMOD-банки грузятся фоном — аудио-отказ
   деградирует, не блокирует.
6. Scope ready → тикет presentation-ready → выгрузка предыдущей сцены.

`MainMenuBootstrap` — короткий путь меню (активация → инициализация →
startup-ready → scenery → presentation-ready).

Новый подсистемный шаг = регистрация в `GameLifetimeScope.Configure` **и**
соответствующая фаза `GameStartupPipeline`.

## 4. Сеть

- **Конфиг**: `ClientConfigurationDefaults` (`Core/Configuration/Contracts/Defaults/`):
  `DefaultServerHost = "test.mines3.firetype.ru"`, `DefaultServerPort = 9090`,
  `DefaultApiPort = 5460` (HTTP-статус-эндпоинт `NetworkStatusEndpoint`).
  Транспорт выбирается по `ClientConfig.Connection.ServerHost/ServerPort`
  (`ConnectionTransportFactory`, DNS-резолв).
- **Транспорт**: `ManagedTcpConnection` (`Networking/Connection/Transport/TCP/`) —
  блокирующий TCP-ридер на фоновом потоке (буфер 64 КиБ, connect timeout 5 с),
  кадровый разбор через библиотечный `PacketBuffer.TryTake` → `ServerPacket.Decode`,
  события маршаллятся на главный поток; decode-ошибки считаются
  (`DecodeErrorCount`) и не рвут поток.
- **Входящие**: события ридера кладутся в `InboundPacketBuffer`
  (ConcurrentQueue; бюджет `4096` пакетов / 16 МиБ —
  `NetworkRuntimeLimits`), главный поток разбирает их в `Update()`
  (`InboundPacketDrain`). `HoldInboundPackets/ReleaseInboundPackets`
  удерживают игровые пакеты до готовности презентации; сессионные пакеты
  (`OpenWindow/CloseWindow/Modal/OpenURL/RuntimeAsset/AuthToken/Ping/
  Disconnect/Reconnect/Outdated`) идут в обход удержания.
- **Handshake**: `ConnectionManager.SendClientHelloIfNeeded` —
  `ClientHelloPacket(ClientVersion=7, OS, OSVersion, HardwareFingerprint =
  SystemInfo.deviceUniqueIdentifier, AuthToken из хранилища)`. Пакеты,
  созданные до hello, буферизуются и flush'атся после него.
- **Токены**: `GameTokenStore` — PlayerPrefs, ключ `"AuthToken6"`;
  `AuthTokenProcessor` сохраняет непустой токен из `AuthTokenPacket`.
- **Reconnect**: `ReconnectBackoff` — ступени {1, 2, 4, 8, 16, 30} с;
  авто-reconnect при неудаче попытки или незавершённом старте мира;
  `MarkWorldReady()` снимает состояние.
- **Исходящие**: `NetworkService.Send(IRootClientPacket)` оборачивает в
  `ClientPacket((uint)DateTimeOffset.UtcNow.Ticks, packet)`;
  `SendAction(IActionClientPacket)` — подставляет позицию локального игрока в
  `ActionClientPacket(X, Y, action)`.
- **Версия**: `ClientProtocolVersion.ClientVersion = 7`
  (`Networking/Processing/Contracts/Version/`); сервер шлёт
  `OutdatedClientPacket` при несоответствии — `StatusProcessor` показывает
  причину и открывает `UpdateURL`.

## 5. Обработка пакетов

`NetworkService` — типизированный хаб `Subscribe<T>/Unsubscribe<T>`: разворачивает
`Lzma/LZ4`-обёртки, раскрывает `HBPacket` в батч (Begin/EndBatch,
`IBatchAwareProcessor`), медленные хендлеры (≥ 4 мс) логируются;
для критических пакетов (`OpenWindow`, `WorldInit`, `PlayerInfo`,
`RobotInfo`, `RobotPosition`, `MapRegion`, `Level`, `Health`, `Basket`)
ошибка диспатча пробрасывается. Маршрутизация — `PacketHandler`
(`Networking/Processing/Dispatch/`, `IStartable`); в нём нет UI и состояния.

| Процессор | Пакеты | Эффект |
|---|---|---|
| `ConnectionProcessor` | Disconnect/Reconnect | `HandleServerDisconnect/Reconnect` |
| `AuthTokenProcessor` | AuthToken | сохранить токен (application-уровень) |
| `ClientConfigProcessor` | ClientConfig | громкости FMOD-шин, текстуры, конфиг-эффекты |
| `StatusProcessor` | Online, Ping, Outdated, Add/ClearStatusLine(s) | `IPlayerStats` + `NetworkStatusModel` |
| `LoadingTipProcessor` | LoadingTip | совет на экране входа (application-уровень) |
| `PlayerInfoProcessor` | PlayerInfo, MovementSpeed, Teleport, RobotInfo, RobotPosition, AutoMineState, FriendlyFireState | спавн локального игрока (BotId), метаданные/позиции роботов → `IRobotService` |
| `PlayerStatsProcessor` | Level, Health, Currency, Geology, Basket, MaxDepth, SkillProgress | `IPlayerStats` (batch-aware) |
| `InventoryProcessor` | Inventory, SelectItem, DeselectItem, ItemCatalog | `IInventoryState`, `IItemPlacementState`, `IItemCatalog` |
| `ClanProcessor` | ShowClan/HideClan | `SetClanId` |
| `MissionProcessor`, `MissionArrowProcessor` | Mission*, MissionArrow | задания, стрелка на карте |
| `PlayerIdentityProcessor` | PlayerInfo, Level | идентичность для бейджа меню (application-уровень) |
| `WorldInitProcessor` | WorldInit | валидация ETag, сброс роботов/зданий, `MapManager.LoadWorldInit`, банки → `IAudioBankManifestState`, манифест → `ITextureService.LoadWorldAssets`; same-world контент-апдейт |
| `MapRegionProcessor` | MapRegion | запись регионов в `IWorldDataStorage` (batch-aware) |
| `BuildingProcessor` | Building, RemoveBuilding | `BuildingManager` |
| `AudioPacketProcessor`, `VisualPacketProcessor` | AudioPacket, VisualPacket | `IServerAudioService` / эффекты; `VisualEffect.Bz` = подтверждение копания |
| `ChatProcessor` | ChatMessageList, LocalChatMessage, ChatMute, ChatList | `ChatEventGateway` |
| `WindowPacketProcessor` | OpenWindow, CloseWindow, Modal, OpenURL | `WindowCommandStream` (см. docs/UI_SYSTEM.md) |
| `ProgrammatorProcessor` | UpdateProgram, ProgramState, BreakpointHit, ProgramMemory | программатор |

## 6. Ассембли (asmdef)

| Сборка | Корень | Назначение |
|---|---|---|
| `Kern.Contracts` | `Assets/Scripts/Contracts` (+53 asmref по фичам) | нейтральные контракты; реализаций нет |
| `Kern.Core` | `Core` | конфиг, lifecycle, локализация, платформа, ресурсы |
| `Kern.Bootstrap` | `Bootstrap` | composition roots, старт, переходы |
| `Kern.AssetPipeline` | `AssetPipeline` | загрузка, кэш, декодирование |
| `Kern.Infrastructure` | `Infrastructure` | FMOD-адаптеры аудио |
| `Kern.Effects` | `Effects` | каталог эффектов, детерминированные частицы |
| `Kern.Diagnostics` | `Diagnostics` | FrameBudget, телеметрия, лог |
| `Kern.Application` | `Game` | геймплей и игрок |
| `Kern.Networking` | `Networking` | транспорт, диспатч, сетевые модели |
| `Kern.Presentation` | `Rendering` | рендер и пост-обработка |
| `Kern.UI` | `UI` | UI Toolkit презентация |
| `Kern.World` | `World` | мир, террейн, свет, стриминг |
| `Kern.Persistence` | `World/Persistence` | мировые слои на диске |
| `Kern.Editor` | `Editor` | editor-инструменты, валидация сборки |
| `Kern.Tests.{Editor,PlayMode,Shared}` | `Tests/…` | тесты |

Вендор: `Assets/Scripts/VContainer`, FMOD `Packages/com.fmod.fmod-for-unity-2-03`,
протокол — `Packages/MinesServerNetworking` (`MinesServer.*` asmdef).
`Rendering/UrpIntegration` — asmref в URP (адаптер активного depth-селектора);
без ссылок на игровые сборки и рефлексии.

## 7. Паттерны

- Модели/gateways/`Action`-события вместо прямых ссылок менеджеров друг на друга.
- UniTask для всей асинхронности; ноль аллокаций в установившемся тике.
- Ввод блокируется только через `IInputBlocker` (реализация `UI/InputBlockState`:
  чат-фокус, пауза, модалки, серверные окна, карта, диагностические окна).
- Координаты сервера — `(0,0)` слева-сверху, Y вниз; конвертация только через
  `WorldCoordinateConverter` и `MapManager.WorldHeight`.
- Одна камера на приложение: `GameplayCamera.BindPersistent` (Bootstrap);
  gameplay-компоненты получают `IGameplayCamera`, `Camera.main` запрещён.
  Меню-сцена рендерится в controller-owned RenderTexture на своём слое.
