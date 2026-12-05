#nullable enable

using MinesServer.Networking.Connection;

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern;
using Kern.Audio;
using Kern.Core.Interfaces;
using MinesServer.Data;
using MinesServer.Networking.Client.Packets;
using MinesServer.Networking.Client.Packets.Actions;
using MinesServer.Networking.Client.Packets.Chat;
using MinesServer.Networking.Client.Packets.Connection;
using MinesServer.Networking.Client.Packets.GUI;
using MinesServer.Networking.Client.Packets.Movement;
using MinesServer.Networking.Client.Packets.Programmator;
using MinesServer.Networking.Client.Packets.Utilities;
using MinesServer.Networking.Server.Packets;
using MinesServer.Networking.Server.Packets.Chat;
using MinesServer.Networking.Server.Packets.Connection;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using MinesServer.Networking.Server.Packets.GUI.Components.Input;
using MinesServer.Networking.Server.Packets.GUI.Components.Visual;
using MinesServer.Networking.Server.Packets.Information;
using MinesServer.Networking.Server.Packets.Information.StatusPanel;
using MinesServer.Networking.Server.Packets.Inventory;
using MinesServer.Networking.Server.Packets.Mission;
using MinesServer.Networking.Server.Packets.Movement;
using MinesServer.Networking.Server.Packets.Utilities;
using MinesServer.Networking.Server.Packets.World;
using MinesServer.Networking.Server.Packets.Programmator;
using MinesServer.Networking.Contracts;
using MinesServer.Networking.Contracts.Packets;
using UnityEngine;
using VContainer;

namespace Kern.Networking.Dummy;
public class DummyConnection : IServerConnection, IDummyConnection, IWorldRegionRequester, Kern.Core.Interfaces.ITransportTraffic
{
    private readonly ITextureStorageService _textureStorage;
    private readonly IRuntimeAssetPaths _assetPaths;
    private readonly IAsyncOperationSupervisor _operations;
    private readonly IRuntimeDebugSettings _debugSettings;
    private readonly DummyConnectionSession _session = new();
    private readonly DummyTransportByteCounter _transportByteCounter = new();
    private readonly DummyScenarioController _scenario;
    private readonly IDummyClock _clock;
    private readonly DummyProgrammatorResponder _programmatorResponder;

    public void RequestWorldRegion(string worldCodeName, RectInt serverRegion)
    {
        _worldState.QueueTerrainRegion(
            worldCodeName,
            serverRegion,
            new Vector2Int(_playerState.X, _playerState.Y),
            SendPacket);
    }

    // Копка открывает кромке тумана породу, что была навсегда чёрной: эти
    // клетки клиенту нужны. Сама изменённая клетка уезжает ответом на действие.
    private void HandleWorldCellChanged(ushort serverX, ushort serverY) =>
        _worldState.QueueFogReveal(serverX, serverY, SendPacket);

    [Inject]
    public DummyConnection(
        ITextureStorageService textureStorage,
        IItemCatalog itemCatalog,
        IAsyncOperationSupervisor operations,
        IRuntimeDebugSettings debugSettings,
        IDummyScenarioSettings scenarioSettings,
        DummyWorldMapSource worldMaps,
        IDummyClock clock,
        IRuntimeAssetPaths assetPaths)
        : this(
            textureStorage,
            itemCatalog,
            operations,
            debugSettings,
            scenarioSettings,
            (IDummyWorldMapSource)worldMaps,
            new DummyTokenStore(),
            clock,
            assetPaths)
    {
    }

    internal DummyConnection(
        ITextureStorageService textureStorage,
        IItemCatalog itemCatalog,
        IAsyncOperationSupervisor operations,
        IRuntimeDebugSettings debugSettings,
        IDummyScenarioSettings scenarioSettings,
        IDummyWorldMapSource worldMaps,
        DummyTokenStore tokenStore,
        IDummyClock clock,
        IRuntimeAssetPaths assetPaths)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _textureStorage = textureStorage;
        _assetPaths = assetPaths;
        _operations = operations;
        _debugSettings = debugSettings;
        _scenario = new DummyScenarioController(scenarioSettings);
        _programmatorResponder = new DummyProgrammatorResponder(SendPacket);
        _worldState = new DummyWorldSimulationState(operations, worldMaps);
        _worldState.WorldCellChanged += HandleWorldCellChanged;
        _authSession = new DummyAuthSession(tokenStore, clock);
        _missionRunner = new DummyMissionRunner(SendPacket);
        _buffManager = new DummyBuffManager(
            SendPacket,
            operations,
            clock,
            _session.IsAlive);
        _inventoryResponder = new DummyInventoryResponder(
            SendPacket,
            _buffManager.ActivateBuff,
            _teleportPositions,
            _playerState.SetHealth,
            _worldState.GetCell,
            _worldState.SetCell);
        _teleportManager = new DummyTeleportManager(
            SendPacket,
            _teleportPositions,
            operations,
            async (destX, destY) =>
            {
                SendPacket(new ServerPacket(new HBPacket(new IHBPacket[]
                {
                    new VisualPacket(VisualEffect.TpOut, 0, _playerState.X, _playerState.Y,
                        Array.Empty<StringPairPacket>()),
                })));
                await _worldState.SendChunksAroundAsync(
                    destX,
                    destY,
                    SendPacket,
                    CancellationToken.None);
                _playerState.SetPosition(destX, destY);
            });
        // _session.IsAlive привязан к жизненному циклу соединения: чат-петля
        // умирает вместе с коннектом (раньше она жила вечно и текла
        // через реконнекты — фиксированный источник мусора).
        _chatSimulator = new DummyChatSimulator(
            SendPacket,
            _session.IsAlive,
            operations,
            clock);
        _chatResponder = new DummyChatResponder(SendPacket, clock);
        _adminCommands = new DummyAdminCommands(
            SendPacket,
            _playerState,
            _worldState,
            clock,
            _mockBotId,
            operations,
            () => _session.LifecycleVersion,
            _session.IsAlive);
        _clanManager = new DummyClanManager(SendPacket);
        _pathFinder = new DummyPathFinder(SendPacket, _worldState.GetCellConfig);
        _movementResponder = new DummyMovementResponder(
            operations,
            clock,
            _playerState,
            _worldState,
            _teleportManager,
            _pathFinder,
            SendPacket,
            () => _debugSettings.IgnoreCollision,
            _mockBotId);
        _actionResponder = new DummyGameplayActionResponder(
            _playerState,
            _worldState,
            _movementResponder,
            _missionRunner,
            _inventoryResponder,
            _chatSimulator,
            clock,
            SendPacket,
            _mockBotId,
            operations,
            () => _session.LifecycleVersion,
            _session.IsAlive);
        _blockSpawner = new DummyBlockSpawner(
            operations,
            clock,
            _worldState,
            _playerState,
            SendPacket,
            _session.IsAlive,
            type => _textureStorage.HasTexture($"cells/{type}"));
        _windowResponder = new DummyWindowResponder(
            SendPacket,
            _buffManager,
            _teleportManager,
            _clanManager,
            _missionRunner,
            _blockSpawner,
            _actionResponder);
        _worldStartup = new DummyWorldStartupResponder(
            operations,
            clock,
            itemCatalog,
            _worldState,
            _playerState,
            _buffManager,
            _chatSimulator,
            _inventoryResponder,
            _missionRunner,
            _teleportPositions,
            SendPacket,
            _session.IsAlive,
            _blockSpawner,
            _actionResponder,
            _textureStorage,
            assetPaths);
    }

    private const long PlayerLevel = 12345;

    private const long PlayerCurrency = 123456;

    public ConnectionStatus ConnectionStatus => _session.Status;

    public event Action<ServerPacket>? OnReceived;
    public event Action? OnConnected;
    public event Action? OnDisconnected;
    public event Action? OnDisconnecting;
    public event Action? OnConnecting;
    // Dummy connection does not decode transport frames, so it has no transport errors to publish.
    event Action<Exception> IConnection<ServerPacket, ClientPacket>.OnError
    {
        add { }
        remove { }
    }

    public int DecodeErrorCount => 0;

    // Всё, что клиент отправил офлайн-серверу; для тестов и отладочных инструментов.
    internal event Action<ClientPacket>? ClientPacketSent;

    private readonly DummyAuthSession _authSession;
    private readonly DummyMissionRunner _missionRunner;
    private readonly DummyBuffManager _buffManager;
    private readonly DummyInventoryResponder _inventoryResponder;
    private readonly DummyTeleportManager _teleportManager;
    private readonly DummyChatSimulator _chatSimulator;
    private readonly DummyChatResponder _chatResponder;
    private readonly DummyAdminCommands _adminCommands;
    private readonly DummyClanManager _clanManager;
    private readonly DummyBlockSpawner _blockSpawner;
    private readonly DummyPathFinder _pathFinder;
    private readonly DummyMovementResponder _movementResponder;
    private readonly DummyGameplayActionResponder _actionResponder;
    private readonly DummyWindowResponder _windowResponder;
    private readonly DummyPlayerSimulationState _playerState = new();
    private readonly DummyWorldSimulationState _worldState;
    private readonly DummyWorldStartupResponder _worldStartup;

    private const ushort _mockBotId = 456;
    private readonly List<(ushort X, ushort Y)> _teleportPositions = new();

    // Сериализует InitWorldAsync: повторный ClientHello (ретрансмит,
    // двойной вход) больше не запускает второй конкурентный init, который
    // рвал мир и гонял распаковку карты одновременно с чтением.

    // Мир, предзапечённый в StreamingAssets: окно диагностики файлов проверяет
    // его дисковый кэш по тому же имени, поэтому источник один — эта константа.
    public const string DefaultWorldCodeName = "pallada";

    public string PrebakedWorldCodeName = DefaultWorldCodeName;

    public void Connect()
    {
        if (!_session.TryBeginConnect(out int lifecycleVersion))
        {
            return;
        }

        _scenario.BeginLifecycle(lifecycleVersion);
        OnConnecting?.Invoke();

        // Run asynchronously, but stay on the Unity Main Thread
        _operations.Run(
            "dummy_connect",
            _ => ConnectAsync(lifecycleVersion));
    }

    private async UniTask ConnectAsync(int lifecycleVersion)
    {
        await _clock.Yield();

        if (_scenario.StallsConnection)
        {
            return;
        }

        if (_scenario.DisconnectsDuringHandshake)
        {
            _session.Stop();
            OnDisconnecting?.Invoke();
            OnDisconnected?.Invoke();
            return;
        }

        if (!_session.TryCompleteConnect(lifecycleVersion))
        {
            return;
        }

        OnConnected?.Invoke();
    }

    public void Disconnect()
    {
        if (!_session.TryBeginDisconnect(out int lifecycleVersion))
        {
            _worldState.Reset();
            _movementResponder.CancelPath();
            _missionRunner.Reset();
            return;
        }

        _worldState.Reset();
        _movementResponder.CancelPath();
        _missionRunner.Reset();

        // Cleared so the buff loop can start again on the next connection.
        // It was never reset, so after one disconnect StartBuffLoop's guard
        // stayed latched and the loop never came back - the mirror image of
        // the other four loops, which had no guard at all and duplicated.
        _buffManager.ResetLoopGuard();

        OnDisconnecting?.Invoke();
        _operations.Run(
            "dummy_disconnect",
            cancellationToken => DisconnectAsync(lifecycleVersion, cancellationToken));
    }

    private async UniTask DisconnectAsync(int lifecycleVersion, CancellationToken cancellationToken)
    {
        await _clock.Delay(100, cancellationToken);

        if (!_session.TryCompleteDisconnect(lifecycleVersion))
        {
            return;
        }

        OnDisconnected?.Invoke();
    }



    public void Dispose()
    {
        // Retires every background loop belonging to this instance. Without
        // this the loops outlive the object that owns them.
        _session.Stop();
        _buffManager.ResetLoopGuard();
        _missionRunner.Reset();

        _worldState.WorldCellChanged -= HandleWorldCellChanged;
        _worldState.Dispose();
        _movementResponder.Dispose();
    }

    public void TriggerDisconnect(string reason)
    {
        OnReceived?.Invoke(new ServerPacket(new MinesServer.Networking.Server.Packets.Connection.DisconnectPacket(reason)));
    }

    public void TriggerReconnect(string reason)
    {
        OnReceived?.Invoke(new ServerPacket(new MinesServer.Networking.Server.Packets.Connection.ReconnectPacket(reason)));
    }

    public long ReceivedBytes => _transportByteCounter.ReceivedBytes;

    private void SendPacket(ServerPacket packet)
    {
        _transportByteCounter.Add(packet.Size);
        OnReceived?.Invoke(packet);
    }

    public void SendAsync(ClientPacket packet)
    {
        ClientPacketSent?.Invoke(packet);
        if (packet.Data is ActionClientPacket actionPacket)
        {
            _actionResponder.Handle(actionPacket);
            return;
        }

        switch (packet.Data)
        {
            case ClientHelloPacket clientHello:
                DummyHelloResponder.Handle(clientHello, _scenario, _session, _authSession,
                    _operations,
                    SendPacket,
                    cancellationToken => DummyWorldInitialization.InitializeAsync(
                        _worldState,
                        _worldStartup,
                        PrebakedWorldCodeName,
                        _session.LifecycleVersion,
                        _authSession.PlayerName,
                        PlayerLevel,
                        PlayerCurrency,
                        _mockBotId,
                        cancellationToken,
                        TriggerDisconnect));
                break;
            case ClientReadyPacket:
                _worldStartup.OnClientReady();
                break;
            case RuntimeAssetRequestPacket runtimeAssets:
                _operations.Run(
                    "dummy_asset_request",
                    _ => DummyAssetResponder.HandleRequestAsync(
                        runtimeAssets,
                        _textureStorage,
                        _assetPaths,
                        SendPacket));
                break;
            case OpenHelpClickPacket:
                break;
            case OpenBuildingsClickPacket:
                break;
            case OpenSettingsClickPacket:
                // Привязки горячих клавиш лежат на сервере: как «Донат»,
                // офлайн-заглушка говорит об этом вместо молчаливого «ничего не произошло».
                SendPacket(new ServerPacket(new ModalWindowPacket(
                    "Горячие клавиши недоступны",
                    "Привязки клавиш 1–9 и 0 хранятся на сервере и доступны только при подключении к нему.",
                    "Понятно",
                    string.Empty)));
                break;
            case OpenProgramListClickPacket:
                SendPacket(new ServerPacket(new OpenProgrammatorPacket()));
                break;
            case ChangeChatColorPacket colorChange:
                _chatResponder.ChangeColor(colorChange);
                break;
            case OpenClanClickPacket:
                _clanManager.HandleOpenClanClick();
                break;
            case QueryChatHistoryPacket qh:
                _chatResponder.SendHistory(qh);
                break;
            case SendLocalChatMessagePacket localMsg:
                _chatResponder.SendLocal(
                    localMsg,
                    _mockBotId,
                    _playerState.X,
                    _playerState.Y);
                break;

            case SendChatMessagePacket globalMsg:
                // Команда не уходит в чат: она обрабатывается и отвечает сама.
                if (!_adminCommands.TryHandle(globalMsg.Message))
                {
                    _chatResponder.SendGlobal(globalMsg);
                }

                break;
            case MinesServer.Networking.Client.Packets.Inventory.SelectItemPacket selectItem:
                _inventoryResponder.Select(selectItem.Item);
                break;
            case MinesServer.Networking.Client.Packets.Inventory.DeselectItemPacket:
                _inventoryResponder.Deselect();
                break;
            case MinesServer.Networking.Client.Packets.Inventory.UseItemPacket:
                _inventoryResponder.Use(
                    _playerState.X,
                    _playerState.Y,
                    _playerState.Direction);
                break;
            case ElementClickPacket elementClick:
                _windowResponder.Handle(
                    elementClick,
                    _playerState.X,
                    _playerState.Y);
                break;
            case SaveProgramPacket saveProgram:
                _programmatorResponder.Save(saveProgram);
                break;
            case StartProgramPacket:
                _programmatorResponder.Start();
                break;
            case PauseProgramPacket:
                _programmatorResponder.Pause();
                break;
            case StopProgramPacket:
                _programmatorResponder.Stop();
                break;
            case ProgramStepInPacket:
            case ProgramStepOutPacket:
            case ProgramStepOverPacket:
                _programmatorResponder.Step();
                break;
            case DeleteProgramClickPacket:
                _programmatorResponder.Delete();
                break;
            case QueryProgramMemoryPacket queryMemory:
                _programmatorResponder.QueryMemory(queryMemory);
                break;
            default:
                break;
        }
    }



}
