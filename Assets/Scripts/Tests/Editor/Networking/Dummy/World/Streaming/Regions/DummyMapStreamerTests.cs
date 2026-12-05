#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern;
using Kern.Networking.Dummy;
using Kern.World;
using Kern.World.Streaming;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets;
using MinesServer.Networking.Server.Packets.World;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.Networking;

// Отправка круга прогруза: клиент получает всё, что в круге видно сквозь туман
// скалы, — и ничего кроме. Темнота — это непрогруженное.
[TestFixture]
public sealed class DummyMapStreamerTests
{
    private const int Chunk = 32;
    private const int Chunks = 8;
    private const int WorldCells = Chunk * Chunks;
    private const int Reach = RockFogVisibleCells.ReachCells;

    private static readonly Vector2Int Center = new(128, 128);

    [Test]
    public void OpenGround_SendsExactlyTheCircle_Once()
    {
        MapLayer layer = new(CellType.Empty);
        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(Center);

        Dictionary<Vector2Int, CellType> cells = Cells(Deliver(
            layer, residency, DummyMapStreamer.CircleRegion(circle), circle));

        Assert.That(cells.Count, Is.EqualTo(CircleCells(circle)), "ровно клетки круга, ни одной дважды");
        Assert.That(cells.Keys.All(key => circle.Contains(key.x, key.y)), Is.True, "ни одной клетки за кругом");
        Assert.That(cells.Values, Is.All.EqualTo(CellType.Empty));
        Assert.That(residency.ChunkCount, Is.EqualTo(18), "5 × 5 чанков без семи дальних задевают круг");

        Assert.That(Deliver(layer, residency, DummyMapStreamer.CircleRegion(circle), circle), Is.Empty, "повторная отправка пуста: клиент всё уже получил");
    }

    // Масса красноскала со штольней насквозь: клиенту уходят штольня и кромка
    // вокруг неё; дальше досягаемости — темнота, её не отправляют ни в
    // красноскале, ни в черноскале. Чанки круга без единой такой клетки
    // помечаются одной незагруженной клеткой — той, что ближе к центру круга.
    [Test]
    public void FogRockDarkness_IsNotSent_AndTheBandAroundGroundIs()
    {
        MapLayer layer = new(CellType.RedRock);
        for (int x = 0; x < WorldCells; x++)
        {
            layer[x, 128] = CellType.Empty;
        }

        for (int y = 160; y < 192; y++)
        {
            for (int x = 160; x < 192; x++)
            {
                layer[x, y] = CellType.BlackRock;
            }
        }

        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(Center);

        List<MapRegionPacket> packets = Deliver(layer, residency, DummyMapStreamer.CircleRegion(circle), circle);
        List<Vector2Int> markers = packets.Where(IsMarker).Select(packet => new Vector2Int(packet.X, packet.Y)).ToList();
        Dictionary<Vector2Int, CellType> cells = Cells(packets.Where(packet => !IsMarker(packet)));

        var expected = new Dictionary<Vector2Int, CellType>();
        for (int y = 0; y < WorldCells; y++)
        {
            for (int x = 0; x < WorldCells; x++)
            {
                if (circle.Contains(x, y) && (!IsFog(layer[x, y]) || NearestGround(layer, x, y) <= Reach))
                {
                    expected[new Vector2Int(x, y)] = layer[x, y];
                }
            }
        }

        Assert.That(cells.Count, Is.EqualTo(expected.Count));
        foreach (KeyValuePair<Vector2Int, CellType> pair in expected)
        {
            Assert.That(
                cells.TryGetValue(pair.Key, out CellType type) && type == pair.Value,
                Is.True,
                $"клетка {pair.Key} ({pair.Value}) должна быть у клиента");
        }

        Assert.That(cells.Values.Count(type => type == CellType.RedRock), Is.GreaterThan(0), "кромка вокруг штольни уехала");
        Assert.That(cells.Values.Any(type => type == CellType.BlackRock), Is.False, "черноскал дальше досягаемости — темнота");
        Assert.That(
            packets.Where(packet => !IsMarker(packet)).Sum(packet => (packet.Width + 1) * (packet.Height + 1)),
            Is.EqualTo(cells.Count),
            "прямоугольники не перекрываются");
        Assert.That(markers, Is.EquivalentTo(ExpectedMarkers(circle, expected)));
        Assert.That(layer.ReadIndices.All(chunkIndex => IsNearCircleChunk(chunkIndex, circle)), Is.True, "чанки за кругом не читаются");
    }

    // Копка в массе далеко от штольни: клиенту открывается ровно порода в
    // пределах досягаемости от новой выкопанной клетки — и ничего больше.
    [Test]
    public void Dig_RevealsTheRockWithinReachOfTheNewGround()
    {
        MapLayer layer = new(CellType.RedRock);
        for (int x = 0; x < WorldCells; x++)
        {
            layer[x, 128] = CellType.Empty;
        }

        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(Center);
        Deliver(layer, residency, DummyMapStreamer.CircleRegion(circle), circle);

        layer[128, 100] = CellType.Empty;

        var halo = new RectInt(128 - Reach, 100 - Reach, (Reach * 2) + 1, (Reach * 2) + 1);
        Dictionary<Vector2Int, CellType> revealed = Cells(Deliver(layer, residency, halo, circle, reconsiderDark: true));

        Assert.That(revealed.Count, Is.EqualTo(((Reach * 2) + 1) * ((Reach * 2) + 1)), "выкопанная клетка и порода в восьми клетках от неё");
        Assert.That(revealed[new Vector2Int(128, 100)], Is.EqualTo(CellType.Empty));
        Assert.That(revealed[new Vector2Int(128 + Reach, 100 + Reach)], Is.EqualTo(CellType.RedRock));
        Assert.That(Deliver(layer, residency, halo, circle, reconsiderDark: true), Is.Empty, "раскрытие однократно");
    }

    // Переезд круга стоит только на новых клетках: уже отправленное не едет.
    [Test]
    public void CircleMove_SendsOnlyTheNewCells()
    {
        MapLayer layer = new(CellType.Empty);
        var residency = new DummyClientResidency();
        WorldLoadCircle first = Circle(Center);
        Deliver(layer, residency, DummyMapStreamer.CircleRegion(first), first);

        var moved = new WorldLoadCircle(new Vector2Int(136, 128), WorldLoadPolicy.RadiusCells);
        Dictionary<Vector2Int, CellType> added = Cells(Deliver(
            layer, residency, DummyMapStreamer.CircleRegion(moved), moved));

        int expected = 0;
        for (int y = 0; y < WorldCells; y++)
        {
            for (int x = 0; x < WorldCells; x++)
            {
                expected += moved.Contains(x, y) && !first.Contains(x, y) ? 1 : 0;
            }
        }

        Assert.That(added.Count, Is.EqualTo(expected));
        Assert.That(added.Keys.Any(key => first.Contains(key.x, key.y)), Is.False, "уже отправленное не повторяется");
    }

    [Test]
    public void CircleAtWorldEdge_ClipsToTheWorld()
    {
        MapLayer layer = new(CellType.Empty);
        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(Vector2Int.zero);

        Dictionary<Vector2Int, CellType> cells = Cells(Deliver(
            layer, residency, DummyMapStreamer.CircleRegion(circle), circle));

        Assert.That(cells.Count, Is.EqualTo(CircleCells(circle)));
        Assert.That(cells.Keys.All(key => key.x >= 0 && key.y >= 0 && key.x < WorldCells && key.y < WorldCells), Is.True);
    }

    // Чанка на сервере нет: клиент получает его клетки круга незагруженными —
    // темнотой, а не ошибку.
    [Test]
    public void MissingServerChunk_ArrivesAsUnloadedCells()
    {
        MapLayer layer = new(CellType.Empty);
        layer.RemoveChunk(2, 2);
        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(new Vector2Int(80, 80));

        Dictionary<Vector2Int, CellType> cells = Cells(Deliver(
            layer, residency, DummyMapStreamer.CircleRegion(circle), circle));

        Assert.That(cells.Count, Is.EqualTo(CircleCells(circle)));
        Assert.That(cells[new Vector2Int(80, 80)], Is.EqualTo(CellType.Unloaded));
        Assert.That(cells[new Vector2Int(96, 96)], Is.EqualTo(CellType.Empty), "соседний чанк на месте");
    }

    [Test]
    public void RegionOutsideTheCircle_SendsNothing()
    {
        MapLayer layer = new(CellType.Empty);
        var residency = new DummyClientResidency();
        WorldLoadCircle circle = Circle(Center);

        Assert.That(Deliver(layer, residency, new RectInt(224, 224, 32, 32), circle), Is.Empty);
    }

    private static WorldLoadCircle Circle(Vector2Int center) => new(center, WorldLoadPolicy.RadiusCells);

    private static bool IsFog(CellType type) => BlockRegistry.Get(type).ClientFog;

    private static bool IsMarker(MapRegionPacket packet) =>
        packet.Width == 0 && packet.Height == 0 && packet.Payload[0] == CellType.Unloaded;

    // Расстояние по Чебышёву до ближайшего грунта (не дальше досягаемости); за
    // краем мира — грунт, как и в отправке.
    private static int NearestGround(MapLayer layer, int x, int y)
    {
        for (int radius = 0; radius <= Reach; radius++)
        {
            for (int offsetY = -radius; offsetY <= radius; offsetY++)
            {
                for (int offsetX = -radius; offsetX <= radius; offsetX++)
                {
                    if (Math.Max(Math.Abs(offsetX), Math.Abs(offsetY)) != radius)
                    {
                        continue;
                    }

                    int cellX = x + offsetX;
                    int cellY = y + offsetY;
                    bool ground = cellX < 0 || cellY < 0 || cellX >= WorldCells || cellY >= WorldCells ||
                        !IsFog(layer[cellX, cellY]);
                    if (ground)
                    {
                        return radius;
                    }
                }
            }
        }

        return Reach + 1;
    }

    private static List<Vector2Int> ExpectedMarkers(WorldLoadCircle circle, Dictionary<Vector2Int, CellType> expected)
    {
        var markers = new List<Vector2Int>();
        for (int chunkX = 0; chunkX < Chunks; chunkX++)
        {
            for (int chunkY = 0; chunkY < Chunks; chunkY++)
            {
                int minX = chunkX * Chunk;
                int minY = chunkY * Chunk;
                bool hasCell = expected.Keys.Any(key =>
                    key.x >= minX && key.x < minX + Chunk && key.y >= minY && key.y < minY + Chunk);
                if (circle.IntersectsRect(minX, minY, Chunk, Chunk) && !hasCell)
                {
                    markers.Add(new Vector2Int(
                        Math.Clamp(Center.x, minX, minX + Chunk - 1),
                        Math.Clamp(Center.y, minY, minY + Chunk - 1)));
                }
            }
        }

        return markers;
    }

    private static bool IsNearCircleChunk(int chunkIndex, WorldLoadCircle circle)
    {
        int chunkX = chunkIndex / Chunks;
        int chunkY = chunkIndex % Chunks;
        for (int x = 0; x < Chunks; x++)
        {
            for (int y = 0; y < Chunks; y++)
            {
                if (Math.Abs(x - chunkX) <= 1 &&
                    Math.Abs(y - chunkY) <= 1 &&
                    circle.IntersectsRect(x * Chunk, y * Chunk, Chunk, Chunk))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int CircleCells(WorldLoadCircle circle)
    {
        int count = 0;
        for (int y = 0; y < WorldCells; y++)
        {
            for (int x = 0; x < WorldCells; x++)
            {
                count += circle.Contains(x, y) ? 1 : 0;
            }
        }

        return count;
    }

    private static List<MapRegionPacket> Deliver(
        MapLayer layer,
        DummyClientResidency residency,
        RectInt region,
        WorldLoadCircle circle,
        bool reconsiderDark = false)
    {
        var sent = new List<ServerPacket>();
        UniTask task = DummyMapStreamer.DeliverAsync(
            layer, residency, region, circle, sent.Add, CancellationToken.None, reconsiderDark);
        if (task.Status == UniTaskStatus.Faulted)
        {
            // Причина падения — в отчёте теста, а не голое «Faulted».
            task.GetAwaiter().GetResult();
        }

        Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Succeeded), "отправка без холодных чанков завершается сразу");
        task.GetAwaiter().GetResult();
        return sent
            .SelectMany(packet => ((HBPacket)packet.Payload).Payload)
            .OfType<MapRegionPacket>()
            .ToList();
    }

    private static Dictionary<Vector2Int, CellType> Cells(IEnumerable<MapRegionPacket> packets)
    {
        var cells = new Dictionary<Vector2Int, CellType>();
        foreach (MapRegionPacket packet in packets)
        {
            int width = packet.Width + 1;
            int height = packet.Height + 1;
            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++)
                {
                    cells[new Vector2Int(packet.X + column, packet.Y + row)] = packet.Payload[(row * width) + column];
                }
            }
        }

        return cells;
    }

    // Слой мира в памяти: чанки 32 × 32 по столбцам, как WorldLayer.
    private sealed class MapLayer : IWorldLayer<CellType>
    {
        private readonly Dictionary<int, CellType[]> _chunks = new();

        public MapLayer(CellType fill)
        {
            for (int index = 0; index < Chunks * Chunks; index++)
            {
                var cells = new CellType[Chunk * Chunk];
                Array.Fill(cells, fill);
                _chunks.Add(index, cells);
            }
        }

        public List<int> ReadIndices { get; } = new();

        public event Action<int, int, int, int>? ChunkLoaded { add { } remove { } }

        public int ChunkSize => Chunk;

        public int WidthChunks => Chunks;

        public int HeightChunks => Chunks;

        public int MaxChunksInMemory => Chunks * Chunks;

        public bool HasDirtyChunks => false;

        public CellType this[int x, int y]
        {
            get => _chunks[(y / Chunk) + ((x / Chunk) * Chunks)][(y % Chunk) + ((x % Chunk) * Chunk)];
            set => _chunks[(y / Chunk) + ((x / Chunk) * Chunks)][(y % Chunk) + ((x % Chunk) * Chunk)] = value;
        }

        public void RemoveChunk(int chunkX, int chunkY) => _chunks.Remove(chunkY + (chunkX * Chunks));

        public ChunkReadResult<CellType> ReadChunk(int chunkIndex, bool touchLRU = true)
        {
            ReadIndices.Add(chunkIndex);
            return _chunks.TryGetValue(chunkIndex, out CellType[]? cells)
                ? new ChunkReadResult<CellType>(ChunkReadStatus.Available, cells, null)
                : new ChunkReadResult<CellType>(ChunkReadStatus.Missing, null, null);
        }

        public void Dispose()
        {
        }

        public void NotifyRegionLoaded(int startX, int startY, int width, int height) =>
            throw new NotSupportedException();

        public IEnumerable<int> GetLoadedChunkIndices() => throw new NotSupportedException();

        public int GetLoadedCount() => throw new NotSupportedException();

        public int GetDirtyCount() => throw new NotSupportedException();

        public CellType GetCell(int x, int y, bool touchLRU = true) => throw new NotSupportedException();

        public CellType GetCellSync(int x, int y, bool touchLRU = true) => throw new NotSupportedException();

        public bool TryGetCell(int x, int y, out CellType value) => throw new NotSupportedException();

        public void SetCell(int x, int y, CellType value) => throw new NotSupportedException();

        public int SetRegion(int startX, int startY, int width, int height, CellType[] cells, int cellsOffset = 0) =>
            throw new NotSupportedException();

        public int SetRegion(
            int startX,
            int startY,
            int width,
            int height,
            ReadOnlySpan<CellType> cells,
            int cellsOffset = 0) => throw new NotSupportedException();

        public CellType[] GetOrCreateChunk(int chunkIndex, bool touchLRU = true) => throw new NotSupportedException();

        public void Flush(bool flushToDisk = false) => throw new NotSupportedException();

        public bool GetChunkIndexAndLocal(int x, int y, out int chunkIndex, out int localIndex) =>
            throw new NotSupportedException();
    }
}
