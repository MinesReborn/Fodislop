#nullable enable

using System;
using System.Collections.Generic;
using Kern.World.Streaming;
using UnityEngine;

namespace Kern.Networking.Dummy;

/// <summary>
/// Что клиент уже получил за это соединение — по клеткам — и где стоял круг
/// прогруза, когда он это получил.
/// </summary>
///
/// Круг переезжает за игроком с гистерезисом (WorldLoadPolicy.SyncStepCells), и
/// на каждом переезде клиенту нужны только новые клетки. Их отделяют две маски
/// строк чанка: Considered — клетки круга, которые уже оценены (отправлены или
/// признаны навсегда чёрными), Delivered — отправленные с данными.
///
/// Чанк, в котором клиент не получил ни одной клетки, помечается маркером —
/// одной незагруженной клеткой: она делает чанк резидентным у клиента, и окно
/// террейна перестаёт его ждать.
internal sealed class DummyClientResidency
{
    private const int ChunkRowBits = 32;

    private readonly Dictionary<int, ChunkDelivery> _chunks = new();

    public bool HasSynced { get; private set; }

    /// <summary>Центр круга последней синхронизации, серверные клетки.</summary>
    public Vector2Int SyncCenter { get; private set; }

    /// <summary>Записей о чанках, которые клиент может держать.</summary>
    public int ChunkCount => _chunks.Count;

    public void Clear()
    {
        _chunks.Clear();
        HasSynced = false;
    }

    /// <summary>Ушёл ли игрок от центра круга дальше шага переезда (или круга ещё не было).</summary>
    public bool NeedsSync(int x, int y)
    {
        if (!HasSynced)
        {
            return true;
        }

        long deltaX = x - SyncCenter.x;
        long deltaY = y - SyncCenter.y;
        long step = WorldLoadPolicy.SyncStepCells;
        return (deltaX * deltaX) + (deltaY * deltaY) >= step * step;
    }

    public void CompleteSync(int x, int y)
    {
        SyncCenter = new Vector2Int(x, y);
        HasSynced = true;
    }

    /// <summary>
    /// Забыть чанки, до которых кругу далеко: записей немного, но вернувшись
    /// сюда, клиент должен получить свежие данные, а не считаться уже
    /// оповещённым. Чанк в запасе ширины чанка остаётся — туда круг вернётся
    /// на ближайших переездах.
    /// </summary>
    public void RetainAround(WorldLoadCircle circle, int chunkSize, int heightChunks)
    {
        if (_chunks.Count == 0)
        {
            return;
        }

        WorldLoadCircle retained = circle with { RadiusCells = circle.RadiusCells + chunkSize };
        List<int>? dropped = null;
        foreach (KeyValuePair<int, ChunkDelivery> chunk in _chunks)
        {
            int chunkX = chunk.Key / heightChunks;
            int chunkY = chunk.Key % heightChunks;
            if (!retained.IntersectsRect(chunkX * chunkSize, chunkY * chunkSize, chunkSize, chunkSize))
            {
                (dropped ??= new List<int>()).Add(chunk.Key);
            }
        }

        if (dropped == null)
        {
            return;
        }

        foreach (int chunkIndex in dropped)
        {
            _chunks.Remove(chunkIndex);
        }
    }

    /// <summary>
    /// Строки чанка, лежащие в области и круге, которые ещё не оценивались
    /// (<paramref name="freshRows"/>), и строки уже отправленного
    /// (<paramref name="deliveredRows"/>). False — оценивать нечего: всё в
    /// круге уже оценено.
    ///
    /// <paramref name="reconsiderDark"/>: клетка мира изменилась — чёрное в
    /// области оценивается заново, а отправленное не повторяется.
    /// </summary>
    public bool TryBeginChunk(
        int chunkX,
        int chunkY,
        int chunkSize,
        int heightChunks,
        in RectInt region,
        in WorldLoadCircle circle,
        uint[] freshRows,
        uint[] deliveredRows,
        bool reconsiderDark = false)
    {
        ChunkDelivery delivery = GetOrAddChunk(chunkX, chunkY, chunkSize, heightChunks);
        int chunkMinX = chunkX * chunkSize;
        int chunkMinY = chunkY * chunkSize;
        bool fresh = false;
        for (int localY = 0; localY < chunkSize; localY++)
        {
            uint done = reconsiderDark ? delivery.Delivered[localY] : delivery.Considered[localY];
            uint row = RowMask(chunkMinX, chunkMinY + localY, chunkSize, region, circle) & ~done;
            freshRows[localY] = row;
            deliveredRows[localY] = delivery.Delivered[localY];
            fresh |= row != 0u;
        }

        return fresh;
    }

    /// <summary>
    /// Запомнить оценку чанка. Возвращает True, когда клиент о чанке ещё не
    /// слышал — не получил ни одной клетки — и ему нужен маркер.
    /// </summary>
    public bool CommitChunk(
        int chunkX,
        int chunkY,
        int chunkSize,
        int heightChunks,
        uint[] freshRows,
        uint[] sentRows)
    {
        ChunkDelivery delivery = GetOrAddChunk(chunkX, chunkY, chunkSize, heightChunks);
        bool sent = false;
        for (int localY = 0; localY < chunkSize; localY++)
        {
            delivery.Considered[localY] |= freshRows[localY];
            delivery.Delivered[localY] |= sentRows[localY];
            sent |= sentRows[localY] != 0u;
        }

        if (delivery.HasDelivered || sent)
        {
            delivery.HasDelivered = true;
            return false;
        }

        if (delivery.MarkerSent)
        {
            return false;
        }

        delivery.MarkerSent = true;
        return true;
    }

    private ChunkDelivery GetOrAddChunk(int chunkX, int chunkY, int chunkSize, int heightChunks)
    {
        if (chunkSize > ChunkRowBits)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize), chunkSize, "Строка чанка не влезает в маску.");
        }

        int chunkIndex = chunkY + (chunkX * heightChunks);
        if (!_chunks.TryGetValue(chunkIndex, out ChunkDelivery? delivery))
        {
            delivery = new ChunkDelivery(chunkSize);
            _chunks.Add(chunkIndex, delivery);
        }

        return delivery;
    }

    // Клетки строки y — прямоугольника области, круга и чанка — в локальных столбцах чанка.
    private static uint RowMask(int chunkMinX, int y, int chunkSize, in RectInt region, in WorldLoadCircle circle)
    {
        if (y < region.yMin || y >= region.yMax || !circle.TryGetRowSpan(y, out int first, out int last))
        {
            return 0u;
        }

        first = Math.Max(Math.Max(first, region.xMin), chunkMinX);
        last = Math.Min(Math.Min(last, region.xMax - 1), chunkMinX + chunkSize - 1);
        return first > last
            ? 0u
            : RowMask(first - chunkMinX, last - first + 1);
    }

    // Биты [firstColumn, firstColumn + width): строка целиком — все 32 бита.
    private static uint RowMask(int firstColumn, int width) =>
        width >= ChunkRowBits
            ? uint.MaxValue
            : ((1u << width) - 1u) << firstColumn;

    private sealed class ChunkDelivery(int rows)
    {
        internal readonly uint[] Considered = new uint[rows];

        internal readonly uint[] Delivered = new uint[rows];

        internal bool HasDelivered;

        internal bool MarkerSent;
    }
}
