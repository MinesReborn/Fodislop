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
  `WindowCommandStream`, `GameplayCameraService`, `HDROutputReconciler`;
  самообновление (§8): `ClientUpdateService`, `ClientUpdateProcessor`,
  экран `ClientUpdatePresenter` на панели загрузки.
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
  Disconnect/Reconnect/Outdated/ClientUpdateInfo`) идут в обход удержания.
- **Handshake**: `ConnectionManager.SendClientHelloIfNeeded` —
  `ClientHelloPacket(ClientVersion=8, OS, OSVersion, HardwareFingerprint =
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
- **Версия**: `ClientProtocolVersion.ClientVersion = 8`
  (`Networking/Processing/Contracts/Version/`). Устаревшему клиенту сервер
  отвечает одним из двух пакетов: `ClientUpdateInfoPacket` — Windows-клиенту с
  апдейтером, обновляется сам (§8); `OutdatedClientPacket` — остальным,
  `StatusProcessor` показывает причину и открывает `UpdateURL`.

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
| `ClientUpdateProcessor` | ClientUpdateInfo | `ClientUpdateService`: начать или уточнить обновление (application-уровень) |
| `PlayerInfoProcessor` | PlayerInfo, MovementSpeed, Teleport, RobotInfo, RobotPosition, AutoMineState, FriendlyFireState | спавн локального игрока (BotId), метаданные/позиции роботов → `IRobotService` |
| `PlayerStatsProcessor` | Level, Health, Currency, Geology, Basket, MaxDepth, SkillProgress | `IPlayerStats` (batch-aware) |
| `InventoryProcessor` | Inventory, SelectItem, DeselectItem | `IInventoryState`, `IItemPlacementState`, `IItemCatalog` |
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
| `Kern.Update` | `Update` | самообновление Windows-клиента; контракт экрана — asmref в `Kern.Contracts` |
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

## 8. Самообновление клиента

Сборка `Kern.Update` (`Assets/Scripts/Update/`) обновляет Windows-клиент без
ручной переустановки. Первая версия с апдейтером — 8: более старые обновляются
по ссылке, как раньше (`OutdatedClientPacket`).

- **Раскладка установки.** Самообновляется только установка вида
  `versions/<номер>/` с `Kern.Launcher.exe`, `current` и `previous` в корне —
  её распознаёт `UpdateLayout.Resolve` по каталогу исполняемого файла. Сборка
  из `Build/Windows` и плоские папки не считаются: там служба не запускается,
  а обязательное обновление предлагает скачать клиент вручную. Игру открывают
  лаунчером: он читает `current` и запускает `versions/<current>/Kern.exe`.
- **Сигнал.** Сервер присылает `ClientUpdateInfoPacket` (актуальная и
  минимальная версии, каталог релиза) после `ClientHelloPacket` и при
  публикации релиза; `ClientUpdateProcessor` отдаёт его `ClientUpdateService`
  (уровень приложения — пакет приходит и в меню, и в игре).
- **Обязательно** (клиент ниже минимума): экран блокирован, релиз качается сам,
  по готовности клиент перезапускается. **Необязательно** (между минимумом и
  актуальной): само ничего не качает — в строке версии меню появляется кнопка
  «Обновить до N» (`IClientUpdateController` → `MenuNavigationPresenter`); по ней
  открывается окно с процентом, шкалой, байтами и скоростью, закачку можно
  отменить (скачанное остаётся для докачки). По готовности окно спрашивает
  «перезапустить / позже»; без ответа установка переключится при выходе.
- **Загрузка** (`ReleaseFetcher` над `ReleaseDownloader`): `manifest.json` +
  `manifest.sig` по адресу `BaseUrl` + платформа; подпись RSA проверяется до
  разбора JSON ключом `ReleaseSigningKey` (тот же, что `ClientReleasePublicKey`
  сервера). Файлы качаются в `versions/<номер>.downloading/` тремя рабочими с
  докачкой (`Range`) и сверяются с SHA-256 манифеста; только отсутствующие и
  изменившиеся — план считает `ReleaseStore.Plan`. Прогресс — живые байты
  (`ReleaseFetcher.ReceivedBytes`: завершённые файлы плюс пришедшее по открытым
  запросам), скорость — скользящая оценка `TransferSpeed`; окно обновляется
  тиками по 100 мс, отчёты серверу — не чаще двух секунд. Уже стоящая в
  `versions/<номер>` версия тоже считается готовой: переключение могло
  оборваться. Данные игрока живут в `Application.persistentDataPath` и
  установкой не трогаются.
- **Переключение.** Рабочие файлы на месте не меняются никогда. Новая версия
  встаёт на место одним переименованием (`ReleaseStore.Finalize`: каждый файл
  сверяется с манифестом, затем `versions/<номер>.downloading` →
  `versions/<номер>`), и установка переключается атомарной записью `current`
  (`AtomicFile`: временный файл, сброс на диск, `File.Replace`). Порядок
  записей рассчитан на обрыв в любой точке (`ReleaseStore.SwitchTo`): лаунчер
  в корне (едет в составе версии), `_update/state`, `previous` — и только
  последним `current`. Пока `current` не сменился, ничего не изменилось; после
  — новая версия либо подтвердится, либо установка вернётся к `previous`.
  Помощник после выхода не нужен: клиент своих файлов не трогает, а новую
  версию после его выхода открывает лаунчер (`--wait <pid>`; нет лаунчера —
  открывается исполняемый файл версии напрямую).
- **Подтверждение и откат.** Лаунчер перед запуском неподтверждённой версии
  (`ReleaseStore.BeginLaunch`, состояние `_update/state`: unconfirmed /
  attempts / running) поднимает `running`; клиент снимает его при обычном
  выходе, а через 30 с работы (`ClientUpdateService.ConfirmAsync`) убирает
  прежнюю версию и состояние. Поднятый флаг при следующем запуске значит, что
  прошлый оборвался сбоем; три таких подряд — версия уходит в `_update/blocked`
  и не ставится сама до кнопки «Повторить», установка возвращается к
  `previous` той же записью `current`. Счёт ведёт лаунчер, поэтому считается и
  сбой до первого скрипта клиента.
- **Отчёты.** `ClientUpdateStatePacket` (стадия, прогресс, код неудачи) уходят
  серверу только после полученного `ClientUpdateInfoPacket`.
- **Экран.** `ClientUpdatePresenter` (`Kern.Bootstrap`) живёт на постоянной
  панели загрузочного экрана (`BootstrapLoadingScreen.OverlayHost`) и повторяет
  его облик; окно необязательного обновления — та же колонка карточкой на
  затемнении (`.upd-card` в `BootstrapLoadingScreen.uss`); тексты — ключи
  `client.update.*` в словарях локализации. Номер версии в строке сборки меню и
  в счётчике кадров — `ClientProtocolVersion.ClientVersion`, тот же, которым
  версию называют сервер, обновление и лаунчер (`Application.version` у всех
  сборок одинаковый).
- **Пределы.** Только Windows x64: на остальных платформах
  `ClientReleasePlatformId.Current` пуст и служба не запускается. После
  перезапуска игрок оказывается в главном меню, а не в мире.

Релиз собирает и подписывает `tools/release/Kern.Release` (ключ — секрет CI,
`.github/workflows/release.yml`): `pack` — архив обновления, которым клиент
докачивает новую версию; `layout` — полная установка (`versions/<версия>/`,
лаунчер, `current`) для новых игроков. Оба лежат в GitHub Release; на сервер
архив обновления импортирует вкладка «Клиент» админ-консоли. Лаунчер —
`tools/launcher/Kern.Launcher` на net48 (встроен в Windows 10/11): решение
принимает `LauncherLogic`, раскладку и состояние он берёт исходниками из
`Kern.Update` — те же файлы читает один код. Проверки без Unity: `dotnet test
Kern.Update.Check.csproj -p:UnityManagedDir=…` — раскладка, хранилище версий,
состояние, решение лаунчера и оценка скорости.
