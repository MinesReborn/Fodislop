#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.Core.Interfaces;
using Kern.World.Streaming;
using Kern.World.Terrain;
using MinesServer.Data;
using MinesServer.Networking.Client.Packets;
using MinesServer.Networking.Server.Packets;
using MinesServer.Networking.Server.Packets.Connection;
using MinesServer.Networking.Server.Packets.Information;
using MinesServer.Networking.Server.Packets.World;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.World;

// Реальный сервер не отдаёт регионы по запросу: чанки приходят сами и только
// вокруг игрока. Пока окно ждало полной резидентности, оно навсегда
// оставалось на первом месте, а дальше экран был чёрным. Здесь проверено, каких
// чанков окно ждёт, а каких — нет.
[TestFixture]
public sealed class TerrainResidencyProbeTests
{
    private const int WorldCells = 256;
    private const int ChunkCells = 32;
    private const int HeightChunks = WorldCells / ChunkCells;
    private const int WindowSize = 30;
    private const int WideWindowSize = 64;

    // Окно с каймой в клетку (32..63 по обеим осям) лежит в одном чанке:
    // столбец 1, серверная строка 6.
    private static readonly Vector2Int WindowOrigin = new(33, 33);
    private const int WindowChunkIndex = 6 + (1 * HeightChunks);

    [TestCase(false)]
    [TestCase(true)]
    public void LoadedChunkIsSettledForAnyTransport(bool canRequestWorldRegion)
    {
        var world = new ProbeWorld(ChunkReadStatus.Available);
        var connection = new ProbeConnection(canRequestWorldRegion);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize);

        Assert.That(settled, Is.True);
        Assert.That(connection.Requests, Is.Empty);
    }

    // Геометрия пробы: окно с каймой читает ровно чанк под собой. Если бы
    // координаты разъехались, остальные тесты проходили бы по чужому чанку.
    [Test]
    public void ProbeReadsExactlyTheChunkUnderTheWindow()
    {
        var world = new ProbeWorld(ChunkReadStatus.Available);

        TerrainResidencyProbe.IsWindowSettled(
            world, world, new ProbeConnection(canRequestWorldRegion: false), WindowOrigin, WindowSize, WindowSize);

        Assert.That(world.Layer.ReadIndices, Is.EqualTo(new[] { WindowChunkIndex }));
    }

    // Транспорт без запроса регионов не привезёт недостающее, пока игрок идёт:
    // ждать такой чанк — навсегда стоять на месте.
    [Test]
    public void MissingChunkDoesNotHoldWindowWhenTransportCannotRequestRegions()
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var connection = new ProbeConnection(canRequestWorldRegion: false);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize);

        Assert.That(settled, Is.True);
        Assert.That(connection.Requests, Is.Empty);
    }

    [Test]
    public void MissingChunkIsRequestedAndHoldsWindowWhenTransportCanRequestRegions()
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var connection = new ProbeConnection(canRequestWorldRegion: true);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize);

        Assert.That(settled, Is.False);
        Assert.That(connection.Requests, Has.Count.EqualTo(1));
        Assert.That(connection.Requests[0].WorldCodeName, Is.EqualTo("test"));
        Assert.That(connection.Requests[0].Region, Is.EqualTo(new RectInt(0, 160, 96, 96)));
    }

    // Чанк, читаемый с диска, доедет сам — его ждёт любой транспорт.
    [TestCase(false)]
    [TestCase(true)]
    public void LoadingChunkHoldsWindowForAnyTransport(bool canRequestWorldRegion)
    {
        var world = new ProbeWorld(ChunkReadStatus.Loading);
        var connection = new ProbeConnection(canRequestWorldRegion);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize);

        Assert.That(settled, Is.False);
    }

    [Test]
    public void FailedChunkHoldsOnlyAWindowThatCanBeRequestedElsewhere()
    {
        var world = new ProbeWorld(ChunkReadStatus.Failed);

        bool pushOnly = TerrainResidencyProbe.IsWindowSettled(
            world, world, new ProbeConnection(canRequestWorldRegion: false), WindowOrigin, WindowSize, WindowSize);
        bool requesting = TerrainResidencyProbe.IsWindowSettled(
            world, world, new ProbeConnection(canRequestWorldRegion: true), WindowOrigin, WindowSize, WindowSize);

        Assert.That(pushOnly, Is.True);
        Assert.That(requesting, Is.False);
    }

    // Один отсутствующий столбец чанков среди загруженных: транспорт с
    // запросом ждёт его и заказывает, транспорт без запроса — идёт дальше.
    [Test]
    public void SingleMissingColumnAmongLoadedFollowsTransportCapability()
    {
        var world = new ProbeWorld(chunkIndex =>
            chunkIndex / HeightChunks == 1 ? ChunkReadStatus.Missing : ChunkReadStatus.Available);
        var pushOnly = new ProbeConnection(canRequestWorldRegion: false);
        var requesting = new ProbeConnection(canRequestWorldRegion: true);

        bool pushOnlySettled = TerrainResidencyProbe.IsWindowSettled(
            world, world, pushOnly, WindowOrigin, WideWindowSize, WideWindowSize);
        bool requestingSettled = TerrainResidencyProbe.IsWindowSettled(
            world, world, requesting, WindowOrigin, WideWindowSize, WideWindowSize);

        Assert.That(pushOnlySettled, Is.True);
        Assert.That(pushOnly.Requests, Is.Empty);
        Assert.That(requestingSettled, Is.False);
        Assert.That(requesting.Requests, Has.Count.EqualTo(1));
    }

    // Догон ищет промежуточное положение через кэш кадра: он обязан ждать
    // ровно то же, что и проба запрошенного окна.
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void FrameCacheFollowsTransportCapability(bool canRequestWorldRegion, bool expectedSettled)
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var cache = new TerrainResidencyProbe.FrameCache();
        cache.BeginFrame(world, world, new ProbeConnection(canRequestWorldRegion), WindowSize, WindowSize);

        Assert.That(cache.ResidencyCallback(WindowOrigin), Is.EqualTo(expectedSettled));
    }

    // Окно террейна больше круга прогруза: чанки за кругом у клиента нет и не
    // будет, транспорт их не пришлёт. С кругом проба таких чанков не читает и
    // не заказывает — иначе окно с запросом регионов навсегда ждало бы их.
    [Test]
    public void ChunksOutsideLoadCircle_NeitherHoldTheWindowNorAreRequested()
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var connection = new ProbeConnection(canRequestWorldRegion: true);
        var farCircle = new WorldLoadCircle(new Vector2Int(200, 20), 54);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize, farCircle);

        Assert.That(settled, Is.True);
        Assert.That(connection.Requests, Is.Empty);
        Assert.That(world.Layer.ReadIndices, Is.Empty, "чанк за кругом проба и не читает");
    }

    // Широкое окно лежит на нескольких чанках, загружен один. Без круга
    // транспорт с запросом ждёт остальные; с кругом вокруг загруженного —
    // окну нужно только оно.
    [Test]
    public void LoadCircleAroundLoadedChunk_SettlesTheWindowWithoutRequests()
    {
        var world = new ProbeWorld(chunkIndex =>
            chunkIndex == WindowChunkIndex ? ChunkReadStatus.Available : ChunkReadStatus.Missing);
        var connection = new ProbeConnection(canRequestWorldRegion: true);
        // Круг задевает только чанк окна: столбец 1, серверная строка 6.
        var circle = new WorldLoadCircle(new Vector2Int(48, 208), 4);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WideWindowSize, WideWindowSize, circle);

        Assert.That(settled, Is.True);
        Assert.That(connection.Requests, Is.Empty);
        Assert.That(world.Layer.ReadIndices, Is.EqualTo(new[] { WindowChunkIndex }));
    }

    // Недостающий чанк внутри круга окно ждёт, а заказ обрезается по чанкам
    // круга: за кругом транспорт всё равно ничего не пришлёт.
    [Test]
    public void MissingChunkInsideLoadCircle_HoldsTheWindowAndRequestsOnlyTheCircle()
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var connection = new ProbeConnection(canRequestWorldRegion: true);
        var circle = new WorldLoadCircle(new Vector2Int(5, 208), 54);

        bool settled = TerrainResidencyProbe.IsWindowSettled(
            world, world, connection, WindowOrigin, WindowSize, WindowSize, circle);

        Assert.That(settled, Is.False);
        Assert.That(connection.Requests, Has.Count.EqualTo(1));
        Assert.That(connection.Requests[0].Region, Is.EqualTo(new RectInt(0, 160, 64, 96)));
    }

    // Догон ищет промежуточное положение через кэш кадра: круг в нём — тот же,
    // что и в пробе запрошенного окна.
    [Test]
    public void FrameCacheFollowsLoadCircle()
    {
        var world = new ProbeWorld(ChunkReadStatus.Missing);
        var cache = new TerrainResidencyProbe.FrameCache();
        cache.BeginFrame(
            world, world, new ProbeConnection(canRequestWorldRegion: true), WindowSize, WindowSize,
            new WorldLoadCircle(new Vector2Int(200, 20), 54));

        Assert.That(cache.ResidencyCallback(WindowOrigin), Is.True);
    }

    private sealed class ProbeWorld : IWorldDataStorage, IMapDataProvider
    {
        public ProbeWorld(ChunkReadStatus status)
            : this(_ => status)
        {
        }

        public ProbeWorld(Func<int, ChunkReadStatus> statusAt)
        {
            Layer = new StatusLayer(statusAt);
        }

        public StatusLayer Layer { get; }

        public IWorldLayer<CellType>? CellLayer => Layer;

        public string GetWorldCodeName() => "test";

        public ushort WorldWidth => WorldCells;

        public ushort WorldHeight => WorldCells;

        public Camera MainCamera => null!;

        public bool IsStandaloneMode => false;

        public CellConfigurationPacket GetCellConfig(CellType type) =>
            CellPacket.Create(passable: true);

        public float GetMoveCooldown(CellType cellType) => 0.1f;

        public float GetMinMoveCooldown() => 0.1f;

        public bool TryGetTileGroup(CellType type, out int groupId)
        {
            groupId = 0;
            return false;
        }

        public Color GetCellMinimapColor(CellType type) => Color.white;

        public Color32 GetCellMinimapColor32(CellType type) => Color.white;

        public bool TryGetAudioBanks(out IReadOnlyList<AssetsDefinitionPacket> banks)
        {
            banks = Array.Empty<AssetsDefinitionPacket>();
            return false;
        }

        public void UpdateMovementSpeeds(MovementSpeedPacket packet)
        {
        }

        public void LoadWorldInit(WorldInitPacket packet)
        {
        }

        public Action? OnWorldInitialized { get; set; }

        public Action? OnWorldDataLoaded { get; set; }

        public bool IsSameWorld(WorldInitPacket packet) => false;

        public void ApplyWorldContent(WorldInitPacket packet)
        {
        }

        public void ResetWorldState()
        {
        }

        public event Action<int, int>? CellChanged { add { } remove { } }

        public event Action<int, int, int, int>? RegionChanged { add { } remove { } }

        public bool IsReady => true;

        public long Revision => 0;

        public void SetCell(int x, int y, CellType type)
        {
        }

        public void SetRegion(int startX, int startY, int width, int height, CellType[] cells)
        {
        }

        public void SetRegion(int startX, int startY, int width, int height, ReadOnlySpan<CellType> cells)
        {
        }

        public CellType GetCell(int x, int y) => CellType.Empty;

        public bool TryGetCell(int x, int y, out CellType cellType)
        {
            cellType = CellType.Empty;
            return true;
        }

        public void InitWorld(string worldCodeName, int width, int height)
        {
        }

        public void Dispose()
        {
        }

        public UniTask DisposeAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;

        public void Flush()
        {
        }

        public UniTask FlushAsync(bool durable, CancellationToken cancellationToken = default) => UniTask.CompletedTask;

        public bool IsInitialized() => true;

        public void EnsureEditorInitialized()
        {
        }

        public void BeginRegionBatch()
        {
        }

        public void EndRegionBatch()
        {
        }
    }

    // Слой, у которого статус чанка задан функцией: проба читает только его.
    private sealed class StatusLayer : IWorldLayer<CellType>
    {
        private readonly Func<int, ChunkReadStatus> _statusAt;
        private readonly CellType[] _loaded = new CellType[ChunkCells * ChunkCells];

        public StatusLayer(Func<int, ChunkReadStatus> statusAt)
        {
            _statusAt = statusAt;
        }

        public List<int> ReadIndices { get; } = new();

        public event Action<int, int, int, int>? ChunkLoaded { add { } remove { } }

        public int ChunkSize => ChunkCells;

        public int WidthChunks => WorldCells / ChunkCells;

        public int HeightChunks => WorldCells / ChunkCells;

        public int MaxChunksInMemory => 1024;

        public bool HasDirtyChunks => false;

        public CellType this[int x, int y]
        {
            get => CellType.Empty;
            set
            {
            }
        }

        public void NotifyRegionLoaded(int startX, int startY, int width, int height)
        {
        }

        public IEnumerable<int> GetLoadedChunkIndices() => Array.Empty<int>();

        public int GetLoadedCount() => 0;

        public int GetDirtyCount() => 0;

        public CellType GetCell(int x, int y, bool touchLRU = true) => CellType.Empty;

        public CellType GetCellSync(int x, int y, bool touchLRU = true) => CellType.Empty;

        public bool TryGetCell(int x, int y, out CellType value)
        {
            value = CellType.Empty;
            return true;
        }

        public void SetCell(int x, int y, CellType value)
        {
        }

        public int SetRegion(int startX, int startY, int width, int height, CellType[] cells, int cellsOffset = 0) => 0;

        public int SetRegion(
            int startX,
            int startY,
            int width,
            int height,
            ReadOnlySpan<CellType> cells,
            int cellsOffset = 0) => 0;

        public CellType[] GetOrCreateChunk(int chunkIndex, bool touchLRU = true) => _loaded;

        public ChunkReadResult<CellType> ReadChunk(int chunkIndex, bool touchLRU = true)
        {
            ReadIndices.Add(chunkIndex);
            ChunkReadStatus status = _statusAt(chunkIndex);
            return new ChunkReadResult<CellType>(
                status,
                status == ChunkReadStatus.Available ? _loaded : null,
                null);
        }

        public void Flush(bool flushToDisk = false)
        {
        }

        public bool GetChunkIndexAndLocal(int x, int y, out int chunkIndex, out int localIndex)
        {
            chunkIndex = -1;
            localIndex = -1;
            return false;
        }

        public void Dispose()
        {
        }
    }

    // Как ConnectionManager: реализует запрос регионов всегда, а доходит он до
    // транспорта только при CanRequestWorldRegion.
    private sealed class ProbeConnection : IConnectionService, IWorldRegionRequester
    {
        public ProbeConnection(bool canRequestWorldRegion)
        {
            CanRequestWorldRegion = canRequestWorldRegion;
        }

        public List<(string WorldCodeName, RectInt Region)> Requests { get; } = new();

        public bool CanRequestWorldRegion { get; }

        public long ReceivedBytes => 0;

        public bool IsConnected => true;

        public bool IsAutoReconnecting => false;

        public bool IsWorldStartupPending => false;

        public bool IsDummy => false;

        public void Connect()
        {
        }

        public void HoldInboundPackets()
        {
        }

        public void ReleaseInboundPackets()
        {
        }

        public void Disconnect()
        {
        }

        public void MarkWorldReady()
        {
        }

        public void TriggerDisconnect(string reason)
        {
        }

        public void TriggerReconnect(string reason)
        {
        }

        public void HandleServerDisconnect(string reason)
        {
        }

        public void HandleServerReconnect()
        {
        }

        public void Send(ClientPacket packet)
        {
        }

        public event Action<ServerPacket>? OnPacketReceived { add { } remove { } }

        public event Action? OnPacketBatchStarted { add { } remove { } }

        public event Action? OnPacketBatchCompleted { add { } remove { } }

        public event Action? OnTransportDisconnected { add { } remove { } }

        public event Action<string>? OnReconnectStatusChanged { add { } remove { } }

        public event Action<string>? OnDisconnectReason { add { } remove { } }

        public event Action? OnReconnectHidden { add { } remove { } }

        public void RequestWorldRegion(string worldCodeName, RectInt serverRegion)
        {
            if (CanRequestWorldRegion)
            {
                Requests.Add((worldCodeName, serverRegion));
            }
        }
    }
}
