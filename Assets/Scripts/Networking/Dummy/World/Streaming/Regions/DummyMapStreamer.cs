#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.World.Streaming;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets;
using MinesServer.Networking.Server.Packets.World;
using UnityEngine;

namespace Kern.Networking.Dummy;

/// <summary>
/// Отправляет клиенту клетки круга прогруза (WorldLoadPolicy) — не квадратным
/// окном чанков. Внутри круга уходят все клетки, кроме навсегда чёрной породы
/// под туманом скалы (RockFogVisibleCells): темнота — это непрогруженное.
/// Что уже отправлено, помнит DummyClientResidency, поэтому переезд круга и
/// повторный заказ стоят только на новых клетках.
/// </summary>
internal static class DummyMapStreamer
{
    private const int ChunkRowBits = 32;

    /// <summary>Квадрат, в который вписан круг: область отправки круга целиком.</summary>
    public static RectInt CircleRegion(WorldLoadCircle circle)
    {
        int size = (circle.RadiusCells * 2) + 1;
        return new RectInt(circle.Center.x - circle.RadiusCells, circle.Center.y - circle.RadiusCells, size, size);
    }

    /// <summary>
    /// Отправить клиенту все не отправленные ещё клетки области, что лежат
    /// в круге и видны сквозь туман скалы; чанки круга без единой такой
    /// клетки пометить маркером. Чанки за кругом не трогает.
    ///
    /// <paramref name="reconsiderDark"/>: область — кромка вокруг клетки,
    /// что изменилась; прежде чёрные клетки в ней оцениваются заново.
    /// </summary>
    public static async UniTask DeliverAsync(
        IWorldLayer<CellType> layer,
        DummyClientResidency residency,
        RectInt region,
        WorldLoadCircle circle,
        Action<ServerPacket> sendPacket,
        CancellationToken cancellationToken,
        bool reconsiderDark = false)
    {
        int chunkSize = layer.ChunkSize;
        int heightChunks = layer.HeightChunks;
        RectInt clipped = Clip(region, layer.WidthChunks * chunkSize, heightChunks * chunkSize);
        if (clipped.width <= 0 || clipped.height <= 0)
        {
            return;
        }

        // Первый проход без ожидания: выбирает чанки с новыми клетками круга и
        // запускает чтение каждого с его восемью соседями — грунт для кромки
        // тумана лежит и за краем чанка. Пока читается первый, читаются и
        // остальные; старый цикл платил кадр ожидания за каждый холодный чанк.
        var workspace = new Workspace(chunkSize);
        List<(int ChunkX, int ChunkY)> pending = workspace.Pending;
        int firstChunkX = clipped.xMin / chunkSize;
        int lastChunkX = (clipped.xMax - 1) / chunkSize;
        int firstChunkY = clipped.yMin / chunkSize;
        int lastChunkY = (clipped.yMax - 1) / chunkSize;
        for (int chunkX = firstChunkX; chunkX <= lastChunkX; chunkX++)
        {
            for (int chunkY = firstChunkY; chunkY <= lastChunkY; chunkY++)
            {
                if (!circle.IntersectsRect(chunkX * chunkSize, chunkY * chunkSize, chunkSize, chunkSize) ||
                    !residency.TryBeginChunk(
                        chunkX, chunkY, chunkSize, heightChunks, clipped, circle, workspace.FreshRows, workspace.DeliveredRows,
                        reconsiderDark))
                {
                    continue;
                }

                pending.Add((chunkX, chunkY));
                for (int neighbourX = chunkX - 1; neighbourX <= chunkX + 1; neighbourX++)
                {
                    for (int neighbourY = chunkY - 1; neighbourY <= chunkY + 1; neighbourY++)
                    {
                        if (neighbourX >= 0 && neighbourX < layer.WidthChunks && neighbourY >= 0 && neighbourY < heightChunks)
                        {
                            layer.ReadChunk(neighbourY + (neighbourX * heightChunks), touchLRU: true);
                        }
                    }
                }
            }
        }

        foreach ((int chunkX, int chunkY) in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await DeliverChunkAsync(
                layer, residency, clipped, circle, chunkX, chunkY, workspace, sendPacket, cancellationToken, reconsiderDark);
        }
    }

    private static async UniTask DeliverChunkAsync(
        IWorldLayer<CellType> layer,
        DummyClientResidency residency,
        RectInt region,
        WorldLoadCircle circle,
        int chunkX,
        int chunkY,
        Workspace workspace,
        Action<ServerPacket> sendPacket,
        CancellationToken cancellationToken,
        bool reconsiderDark)
    {
        int chunkSize = workspace.ChunkSize;
        int heightChunks = layer.HeightChunks;
        if (!residency.TryBeginChunk(
                chunkX, chunkY, chunkSize, heightChunks, region, circle, workspace.FreshRows, workspace.DeliveredRows,
                reconsiderDark))
        {
            return;
        }

        int reach = RockFogVisibleCells.ReachCells;
        int paddedSize = RockFogVisibleCells.PaddedSize(chunkSize);
        CellType[] center = workspace.Absent;
        for (int neighbourX = chunkX - 1; neighbourX <= chunkX + 1; neighbourX++)
        {
            for (int neighbourY = chunkY - 1; neighbourY <= chunkY + 1; neighbourY++)
            {
                bool inside = neighbourX >= 0 && neighbourX < layer.WidthChunks &&
                    neighbourY >= 0 && neighbourY < heightChunks;
                CellType[] cells = inside
                    ? await ReadChunkAsync(layer, neighbourX, neighbourY, workspace.Absent, cancellationToken)
                    : workspace.Absent;
                if (neighbourX == chunkX && neighbourY == chunkY)
                {
                    center = cells;
                }

                CopyChunk(
                    cells,
                    workspace.Padded,
                    paddedSize,
                    (neighbourX - chunkX) * chunkSize + reach,
                    (neighbourY - chunkY) * chunkSize + reach,
                    chunkSize);
            }
        }

        RockFogVisibleCells.Compute(
            workspace.Padded, chunkSize, workspace.VisibleRows, workspace.GroundDistance, workspace.Queue);
        uint[] sentRows = workspace.SentRows;
        for (int localY = 0; localY < chunkSize; localY++)
        {
            sentRows[localY] = workspace.FreshRows[localY] &
                workspace.VisibleRows[localY] &
                ~workspace.DeliveredRows[localY];
        }

        // Запоминание идёт до отправки, а отправка — одним пакетом на чанк:
        // отмена между чанками оставляет каждую пару «запомнено — отправлено»
        // целой.
        bool sendMarker = residency.CommitChunk(
            chunkX, chunkY, chunkSize, heightChunks, workspace.FreshRows, sentRows);
        CollectRects(sentRows, chunkSize, workspace);
        int chunkMinX = chunkX * chunkSize;
        int chunkMinY = chunkY * chunkSize;
        if (workspace.Rects.Count > 0)
        {
            var packets = new IHBPacket[workspace.Rects.Count];
            for (int index = 0; index < packets.Length; index++)
            {
                RectInt rect = workspace.Rects[index];
                packets[index] = new MapRegionPacket(
                    (ushort)(chunkMinX + rect.x),
                    (ushort)(chunkMinY + rect.y),
                    (byte)(rect.width - 1),
                    (byte)(rect.height - 1),
                    PackPayload(center, chunkSize, rect));
            }

            sendPacket(new ServerPacket(new HBPacket(packets)));
        }
        else if (sendMarker)
        {
            // Клиент о чанке не слышал, а слать нечего: все его клетки круга
            // навсегда чёрные. Одна незагруженная клетка делает чанк у клиента
            // резидентным — нулями, — и окно террейна перестаёт его ждать.
            sendPacket(new ServerPacket(new HBPacket(new IHBPacket[]
            {
                new MapRegionPacket(
                    (ushort)MarkerColumn(circle, chunkMinX, chunkSize),
                    (ushort)MarkerRow(circle, chunkMinY, chunkSize),
                    0,
                    0,
                    new[] { CellType.Unloaded }),
            })));
        }
    }

    // Чанк задевает круг, значит клетка круга, ближайшая к его центру, лежит в чанке.
    private static int MarkerColumn(WorldLoadCircle circle, int chunkMinX, int chunkSize) =>
        Math.Clamp(circle.Center.x, chunkMinX, chunkMinX + chunkSize - 1);

    private static int MarkerRow(WorldLoadCircle circle, int chunkMinY, int chunkSize) =>
        Math.Clamp(circle.Center.y, chunkMinY, chunkMinY + chunkSize - 1);

    private static RectInt Clip(RectInt region, int worldWidth, int worldHeight)
    {
        int minX = Math.Max(region.xMin, 0);
        int minY = Math.Max(region.yMin, 0);
        int maxX = Math.Min(region.xMax, worldWidth);
        int maxY = Math.Min(region.yMax, worldHeight);
        return new RectInt(minX, minY, maxX - minX, maxY - minY);
    }

    private static async UniTask<CellType[]> ReadChunkAsync(
        IWorldLayer<CellType> layer,
        int chunkX,
        int chunkY,
        CellType[] absent,
        CancellationToken cancellationToken)
    {
        int chunkIndex = chunkY + (chunkX * layer.HeightChunks);
        ChunkReadResult<CellType> result = layer.ReadChunk(chunkIndex, touchLRU: true);
        while (result.Status == ChunkReadStatus.Loading)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            result = layer.ReadChunk(chunkIndex, touchLRU: true);
        }

        if (result.Status == ChunkReadStatus.Failed)
        {
            throw new InvalidOperationException($"Failed to load map chunk {chunkIndex}.", result.Error);
        }

        // Чанка на сервере нет: клиент получает его как незагруженный — темноту.
        return result.Status == ChunkReadStatus.Available && result.Data != null ? result.Data : absent;
    }

    // Хранилище лежит по столбцам (ly + lx × chunkSize), окно — по строкам.
    // В окно входит только кромка соседа шириной в досягаемость тумана: край
    // окна отстоит от чанка на reach, а сосед начинается за его границей.
    // Девять кусков — чанк и восемь соседей — покрывают окно без прорех.
    private static void CopyChunk(
        CellType[] source,
        CellType[] padded,
        int paddedSize,
        int offsetX,
        int offsetY,
        int chunkSize)
    {
        int firstX = Math.Max(offsetX, 0);
        int lastX = Math.Min(offsetX + chunkSize, paddedSize);
        int firstY = Math.Max(offsetY, 0);
        int lastY = Math.Min(offsetY + chunkSize, paddedSize);
        for (int paddedX = firstX; paddedX < lastX; paddedX++)
        {
            int sourceColumn = (paddedX - offsetX) * chunkSize;
            for (int paddedY = firstY; paddedY < lastY; paddedY++)
            {
                padded[(paddedY * paddedSize) + paddedX] = source[sourceColumn + (paddedY - offsetY)];
            }
        }
    }

    // Прямоугольники отправки из масок строк: сливаются по вертикали только
    // строки с одинаковым отрезком, поэтому число пакетов мало, а накрытие
    // точно повторяет маску.
    private static void CollectRects(uint[] rows, int chunkSize, Workspace workspace)
    {
        List<Run> open = workspace.OpenRuns;
        List<Run> next = workspace.NextRuns;
        List<RectInt> rects = workspace.Rects;
        open.Clear();
        rects.Clear();
        for (int y = 0; y < chunkSize; y++)
        {
            next.Clear();
            uint row = rows[y];
            while (row != 0u)
            {
                int first = FirstSetBit(row);
                uint rest = row >> first;
                int width = rest == uint.MaxValue ? ChunkRowBits : FirstSetBit(~rest);
                row = width >= ChunkRowBits ? 0u : rest >> width;
                bool extended = false;
                for (int index = 0; index < open.Count; index++)
                {
                    if (open[index].First == first && open[index].Width == width)
                    {
                        next.Add(new Run(first, width, open[index].Top));
                        open.RemoveAt(index);
                        extended = true;
                        break;
                    }
                }

                if (!extended)
                {
                    next.Add(new Run(first, width, y));
                }
            }

            CloseRuns(open, rects, y);
            (open, next) = (next, open);
        }

        CloseRuns(open, rects, chunkSize);
        workspace.OpenRuns = open;
        workspace.NextRuns = next;
    }

    private static int FirstSetBit(uint value)
    {
        int index = 0;
        while ((value & 1u) == 0u)
        {
            value >>= 1;
            index++;
        }

        return index;
    }

    private static void CloseRuns(List<Run> runs, List<RectInt> rects, int bottom)
    {
        for (int index = 0; index < runs.Count; index++)
        {
            Run run = runs[index];
            rects.Add(new RectInt(run.First, run.Top, run.Width, bottom - run.Top));
        }

        runs.Clear();
    }

    private static CellType[] PackPayload(CellType[] chunk, int chunkSize, RectInt rect)
    {
        var payload = new CellType[rect.width * rect.height];
        int index = 0;
        for (int row = 0; row < rect.height; row++)
        {
            int line = rect.y + row;
            for (int column = 0; column < rect.width; column++)
            {
                payload[index++] = chunk[line + ((rect.x + column) * chunkSize)];
            }
        }

        return payload;
    }

    private readonly record struct Run(int First, int Width, int Top);

    // Буферы одной отправки: на чанк приходятся только новые клетки, и
    // перевыделение на каждый было бы основной ценой переезда круга.
    private sealed class Workspace
    {
        internal readonly uint[] DeliveredRows;
        internal readonly uint[] FreshRows;
        internal readonly uint[] SentRows;
        internal readonly uint[] VisibleRows;
        internal readonly CellType[] Absent;
        internal readonly CellType[] Padded;
        internal readonly byte[] GroundDistance;
        internal readonly int[] Queue;
        internal readonly List<RectInt> Rects = new();
        internal List<Run> OpenRuns = new();
        internal List<Run> NextRuns = new();
        internal readonly List<(int ChunkX, int ChunkY)> Pending = new();

        internal Workspace(int chunkSize)
        {
            ChunkSize = chunkSize;
            DeliveredRows = new uint[chunkSize];
            FreshRows = new uint[chunkSize];
            SentRows = new uint[chunkSize];
            VisibleRows = new uint[chunkSize];
            Absent = new CellType[chunkSize * chunkSize];
            int paddedSize = RockFogVisibleCells.PaddedSize(chunkSize);
            Padded = new CellType[paddedSize * paddedSize];
            GroundDistance = new byte[Padded.Length];
            Queue = new int[Padded.Length];
        }

        internal int ChunkSize { get; }
    }
}
