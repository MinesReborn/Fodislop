#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.World.Streaming;
using MinesServer.Data;
using UnityEngine;

namespace Kern.World.Terrain;

/// <summary>
/// Готовы ли данные окна к сборке — и если нет, заказать недостающее у
/// транспорта, который это умеет.
/// </summary>
///
/// Готовность (<see cref="IsWindowSettled"/>) у транспорта с запросом регионов
/// совпадает с полной резидентностью. Для старта прогрузки достаточно хоть одного
/// доступного чанка (<see cref="HasAnyResidentData"/>): недогруженные места
/// остаются пустыми и зарастают по мере прихода данных (ChunkLoaded → dirty →
/// TryPatch), поэтому ждать «всё или ничего» для первого билда больше не нужно.
///
/// Окно террейна больше круга прогруза (WorldLoadPolicy): чанки за кругом у
/// клиента нет и не будет. С кругом проба смотрит только чанки круга — их окно
/// ждёт и заказывает, — а остальное собирает как темноту.
public static class TerrainResidencyProbe
{
    /// <summary>
    /// Chunk statuses are stable during one synchronous terrain plan. Reuse
    /// the first read across candidate windows so overlapping probes touch an
    /// LRU node only once per frame.
    ///
    /// Stable-frame work is one full requested-window probe. A partial advance
    /// checks at most five additional candidates; worst-case unique reads are
    /// the union of six chunk rectangles, bounded by six window footprints.
    /// The dictionary retains its peak capacity on the planner and is cleared
    /// without per-frame allocation. [TerrainStall] reports probes, unique
    /// ReadChunk calls, and avoided repeated reads.
    /// </summary>
    internal sealed class FrameCache
    {
        private readonly Dictionary<int, ChunkReadStatus> _statuses = new(64);
        private IWorldLayer<CellType>? _layer;
        private IWorldDataStorage? _storage;
        private IMapDataProvider? _mapData;
        private WorldLoadCircle? _loadCircle;
        private int _worldWidth;
        private int _worldHeight;
        private int _chunkSize;
        private int _windowWidth;
        private int _windowHeight;

        public FrameCache()
        {
            ResidencyCallback = IsWindowSettled;
        }

        public Func<Vector2Int, bool> ResidencyCallback { get; }

        /// <summary>Транспорт поиска умеет запрашивать недостающие чанки.</summary>
        public bool CanFetchMissing { get; private set; }

        public int ChunkReads { get; private set; }

        public int CacheHits { get; private set; }

        public int ProbeCalls { get; private set; }

        public int LRUTouches { get; private set; }

        public void BeginFrame(
            IWorldDataStorage? storage,
            IMapDataProvider? mapData,
            IConnectionService? connectionService,
            int windowWidth,
            int windowHeight,
            WorldLoadCircle? loadCircle = null)
        {
            _statuses.Clear();
            ChunkReads = 0;
            CacheHits = 0;
            ProbeCalls = 0;
            LRUTouches = 0;
            _storage = storage;
            _mapData = mapData;
            _loadCircle = loadCircle;
            _windowWidth = windowWidth;
            _windowHeight = windowHeight;
            CanFetchMissing = connectionService?.CanRequestWorldRegion == true;
        }

        private bool IsWindowSettled(Vector2Int position) =>
            TerrainResidencyProbe.IsWindowSettled(
                storage: _storage,
                mapData: _mapData,
                connectionService: null,
                gridPosition: position,
                width: _windowWidth,
                height: _windowHeight,
                frameCache: this,
                loadCircle: _loadCircle);

        public ChunkReadStatus ReadStatus(
            IWorldLayer<CellType> layer,
            int chunkIndex,
            bool refreshLRU = false)
        {
            if (_statuses.TryGetValue(chunkIndex, out ChunkReadStatus status))
            {
                CacheHits++;
                if (refreshLRU && status == ChunkReadStatus.Available)
                {
                    layer.ReadChunk(chunkIndex, touchLRU: true);
                    LRUTouches++;
                }

                return status;
            }

            status = layer.ReadChunk(chunkIndex, touchLRU: true).Status;
            _statuses.Add(chunkIndex, status);
            ChunkReads++;
            if (status == ChunkReadStatus.Available)
            {
                LRUTouches++;
            }

            return status;
        }

        public void PrepareLayer(IWorldLayer<CellType> layer, int worldWidth, int worldHeight)
        {
            int chunkSize = layer.ChunkSize;
            if (ReferenceEquals(_layer, layer) &&
                _worldWidth == worldWidth &&
                _worldHeight == worldHeight &&
                _chunkSize == chunkSize)
            {
                return;
            }

            _statuses.Clear();
            _layer = layer;
            _worldWidth = worldWidth;
            _worldHeight = worldHeight;
            _chunkSize = chunkSize;
        }

        public void RecordProbe() => ProbeCalls++;
    }

    /// <summary>
    /// Готовы ли данные окна к сборке. Ждать стоит только то, что приедет само:
    /// чанк, который читается с диска, и — у транспорта с запросом регионов
    /// (<see cref="IWorldRegionRequester"/>) — отсутствующий чанк. Транспорт
    /// без запроса присылает чанки сам и только вокруг игрока, поэтому у него
    /// отсутствующий чанк окно не задерживает: иначе окно навсегда оставалось
    /// на первом месте, а дальше экран был чёрным.
    ///
    /// Ничего не заказывает — этим можно щупать промежуточные положения окна,
    /// не поднимая сетевого трафика.
    /// </summary>
    public static bool IsWindowSettled(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        Vector2Int gridPosition,
        int width,
        int height) =>
        Probe(storage, mapData, null, gridPosition, width, height);

    /// <summary>
    /// То же самое, но недостающие чанки заказываются у транспорта, который
    /// умеет их запрашивать, — и только у него они задерживают окно.
    /// </summary>
    /// <remarks>
    /// loadCircle — круг прогруза в серверных клетках: окно ждёт и заказывает
    /// только чанки, которые его задевают. Без круга — все чанки окна.
    /// </remarks>
    public static bool IsWindowSettled(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        IConnectionService? connectionService,
        Vector2Int gridPosition,
        int width,
        int height,
        WorldLoadCircle? loadCircle = null) =>
        Probe(storage, mapData, connectionService, gridPosition, width, height, loadCircle: loadCircle);

    internal static bool IsWindowSettled(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        IConnectionService? connectionService,
        Vector2Int gridPosition,
        int width,
        int height,
        FrameCache frameCache,
        WorldLoadCircle? loadCircle = null) =>
        Probe(storage, mapData, connectionService, gridPosition, width, height, frameCache, loadCircle: loadCircle);

    internal static void TouchWindow(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        Vector2Int gridPosition,
        int width,
        int height,
        FrameCache frameCache) =>
        Probe(storage, mapData, null, gridPosition, width, height, frameCache, refreshLRU: true);

    /// <summary>
    /// Есть ли в окне хоть один доступный чанк. Ничего не заказывает.
    /// </summary>
    ///
    /// Позволяет начать строить окно с первого пришедшего пакета любого размера:
    /// пока данных нет вовсе, планировщик продолжает ждать; как только пришла
    /// первая пачка чанков — окно строится, а недогруженные области остаются
    /// пустыми и заполняются по мере прихода следующих регионов.
    public static bool HasAnyResidentData(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        Vector2Int gridPosition,
        int width,
        int height)
    {
        WindowChunkGeom geom = WindowChunkGeom.Compute(storage, mapData, gridPosition, width, height);
        if (geom.Layer == null)
        {
            return false;
        }

        if (geom.OutOfWorld)
        {
            return true;
        }

        for (int chunkX = geom.FirstChunkX; chunkX <= geom.LastChunkX; chunkX++)
        {
            for (int chunkY = geom.FirstChunkY; chunkY <= geom.LastChunkY; chunkY++)
            {
                if (geom.ReadChunk(chunkX, chunkY, touchLRU: true).Status == ChunkReadStatus.Available)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Probe(
        IWorldDataStorage? storage,
        IMapDataProvider? mapData,
        IConnectionService? connectionService,
        Vector2Int gridPosition,
        int width,
        int height,
        FrameCache? frameCache = null,
        bool refreshLRU = false,
        WorldLoadCircle? loadCircle = null)
    {
        frameCache?.RecordProbe();
        WindowChunkGeom geom = WindowChunkGeom.Compute(storage, mapData, gridPosition, width, height);
        if (geom.Layer == null)
        {
            return false;
        }

        if (geom.OutOfWorld)
        {
            return true;
        }

        frameCache?.PrepareLayer(geom.Layer, geom.WorldWidth, geom.WorldHeight);

        // Ждать отсутствующий чанк имеет смысл, лишь пока транспорт привезёт
        // его по запросу; чтение с диска заканчивается и само.
        bool canFetchMissing = frameCache != null
            ? frameCache.CanFetchMissing
            : connectionService?.CanRequestWorldRegion == true;
        int chunkSize = geom.Layer.ChunkSize;
        bool settled = true;
        bool missing = false;
        for (int chunkX = geom.FirstChunkX; chunkX <= geom.LastChunkX; chunkX++)
        {
            for (int chunkY = geom.FirstChunkY; chunkY <= geom.LastChunkY; chunkY++)
            {
                // Чанк за кругом прогруза у клиента не появится: окно его не
                // ждёт и не заказывает, клетки остаются темнотой.
                if (loadCircle is { } circle &&
                    !circle.IntersectsRect(chunkX * chunkSize, chunkY * chunkSize, chunkSize, chunkSize))
                {
                    continue;
                }

                int chunkIndex = chunkY + (chunkX * geom.Layer.HeightChunks);
                ChunkReadStatus status = frameCache == null
                    ? geom.ReadChunk(chunkX, chunkY, touchLRU: true).Status
                    : frameCache.ReadStatus(geom.Layer, chunkIndex, refreshLRU);
                settled &= canFetchMissing
                    ? status == ChunkReadStatus.Available
                    : status != ChunkReadStatus.Loading;
                missing |= status == ChunkReadStatus.Missing;
            }
        }

        if (missing && connectionService is IWorldRegionRequester requester)
        {
            // Заказ выравнивается по границам чанков и берётся с запасом в
            // чанк во все стороны, поэтому повторный запрос не сбрасывает
            // ещё идущую загрузку на каждом шаге камеры.
            int requestMinX = Mathf.Max(0, (geom.FirstChunkX - 1) * chunkSize);
            int requestMinY = Mathf.Max(0, (geom.FirstChunkY - 1) * chunkSize);
            int requestMaxX = Mathf.Min(geom.WorldWidth - 1, ((geom.LastChunkX + 2) * chunkSize) - 1);
            int requestMaxY = Mathf.Min(geom.WorldHeight - 1, ((geom.LastChunkY + 2) * chunkSize) - 1);
            if (loadCircle is { } requestCircle)
            {
                // За кругом транспорт всё равно ничего не пришлёт: заказ
                // обрезается по чанкам круга.
                (int circleMinX, int circleMaxX) = ChunkSpan(requestCircle.Center.x, requestCircle.RadiusCells, chunkSize);
                (int circleMinY, int circleMaxY) = ChunkSpan(requestCircle.Center.y, requestCircle.RadiusCells, chunkSize);
                requestMinX = Math.Max(requestMinX, circleMinX);
                requestMinY = Math.Max(requestMinY, circleMinY);
                requestMaxX = Math.Min(requestMaxX, circleMaxX);
                requestMaxY = Math.Min(requestMaxY, circleMaxY);
            }

            if (requestMaxX >= requestMinX && requestMaxY >= requestMinY)
            {
                requester.RequestWorldRegion(
                    geom.WorldCodeName,
                    new RectInt(
                        requestMinX,
                        requestMinY,
                        requestMaxX - requestMinX + 1,
                        requestMaxY - requestMinY + 1));
            }
        }

        return settled;
    }

    // Прямоугольник клеток, в который ложатся чанки, задевающие отрезок
    // [center − radius, center + radius].
    private static (int MinCell, int MaxCell) ChunkSpan(int center, int radius, int chunkSize)
    {
        int firstChunk = FloorDiv(center - radius, chunkSize);
        int lastChunk = FloorDiv(center + radius, chunkSize);
        return (firstChunk * chunkSize, ((lastChunk + 1) * chunkSize) - 1);
    }

    private static int FloorDiv(int value, int divisor)
    {
        return value >= 0
            ? value / divisor
            : -((-value + divisor - 1) / divisor);
    }

    /// <summary>
    /// Геометрия окна в терминах покрывающих чанков и границ мира. Общая для
    /// всех проверок резидентности, чтобы математика (и запроса региона, и
    /// проверки «есть данные») не расходилась.
    /// </summary>
    private readonly struct WindowChunkGeom
    {
        public readonly IWorldLayer<CellType>? Layer;
        public readonly string WorldCodeName;
        public readonly int WorldWidth;
        public readonly int WorldHeight;
        public readonly bool OutOfWorld;
        public readonly int FirstChunkX;
        public readonly int LastChunkX;
        public readonly int FirstChunkY;
        public readonly int LastChunkY;

        private WindowChunkGeom(
            IWorldLayer<CellType>? layer,
            string worldCodeName,
            int worldWidth,
            int worldHeight,
            bool outOfWorld,
            int firstChunkX,
            int lastChunkX,
            int firstChunkY,
            int lastChunkY)
        {
            Layer = layer;
            WorldCodeName = worldCodeName;
            WorldWidth = worldWidth;
            WorldHeight = worldHeight;
            OutOfWorld = outOfWorld;
            FirstChunkX = firstChunkX;
            LastChunkX = lastChunkX;
            FirstChunkY = firstChunkY;
            LastChunkY = lastChunkY;
        }

        public static WindowChunkGeom Compute(
            IWorldDataStorage? storage,
            IMapDataProvider? mapData,
            Vector2Int gridPosition,
            int width,
            int height)
        {
            if (storage?.CellLayer is not { } layer || mapData == null)
            {
                return new WindowChunkGeom(null, string.Empty, 0, 0, false, 0, 0, 0, 0);
            }

            int worldWidth = mapData.WorldWidth;
            int worldHeight = mapData.WorldHeight;
            int minX = Mathf.Max(0, gridPosition.x - 1);
            int maxX = Mathf.Min(worldWidth - 1, gridPosition.x + width);
            int unityMinY = Mathf.Max(0, gridPosition.y - 1);
            int unityMaxY = Mathf.Min(worldHeight - 1, gridPosition.y + height);
            if (minX > maxX || unityMinY > unityMaxY)
            {
                return new WindowChunkGeom(layer, storage.GetWorldCodeName(), worldWidth, worldHeight, true, 0, 0, 0, 0);
            }

            int serverMinY = WorldCoordinateConverter.UnityToServerY(unityMaxY, worldHeight);
            int serverMaxY = WorldCoordinateConverter.UnityToServerY(unityMinY, worldHeight);

            int chunkSize = layer.ChunkSize;
            return new WindowChunkGeom(
                layer,
                storage.GetWorldCodeName(),
                worldWidth,
                worldHeight,
                false,
                minX / chunkSize,
                maxX / chunkSize,
                serverMinY / chunkSize,
                serverMaxY / chunkSize);
        }

        public ChunkReadResult<CellType> ReadChunk(int chunkX, int chunkY, bool touchLRU) =>
            Layer!.ReadChunk(chunkY + (chunkX * Layer.HeightChunks), touchLRU);
    }
}
