#nullable enable

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern;
using Kern.World.Streaming;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets;
using UnityEngine;

namespace Kern.Networking.Dummy;

/// <summary>
/// Подкачка мира клиенту: круг прогруза вокруг игрока (WorldLoadPolicy) и
/// заказы регионов от окна террейна. Что клиент уже получил, помнит
/// резидентность (<see cref="Residency"/>); обе дороги отправки сводятся к
/// одной — дослать новые клетки круга.
/// </summary>
internal sealed class DummyWorldStreamingCoordinator
{
    private readonly DummyClientResidency _residency = new();
    private CancellationTokenSource? _activeStreamingRequest;
    private CancellationTokenSource? _terrainRequestCancellation;
    private RectInt? _requestedTerrainRegion;

    public DummyClientResidency Residency => _residency;

    public void Reset()
    {
        DummyRequestCoordinator.CancelRequest(ref _terrainRequestCancellation);
        _requestedTerrainRegion = null;
        DummyRequestCoordinator.CancelRequest(ref _activeStreamingRequest);
        _residency.Clear();
    }

    public void ResetWindow()
    {
        _residency.Clear();
    }

    public void CancelTerrainRequest()
    {
        DummyRequestCoordinator.CancelRequest(ref _terrainRequestCancellation);
        _requestedTerrainRegion = null;
    }

    /// <summary>
    /// Нужен ли новый запрос региона, или уже идущий его покрывает.
    /// </summary>
    ///
    /// Сравнение на точное равенство здесь было тем, из-за чего поток чанков
    /// рвался при ходьбе. Запрос региона идёт каждый кадр, пока окно не
    /// резидентно; окно едет, прямоугольник каждый кадр другой — значит новый
    /// запрос, а он ОТМЕНЯЕТ предыдущий. Чанки успевали доехать только если
    /// игрок стоял на месте, а при движении приходили рывками, и каждый рывок
    /// был провисом в террейне.
    ///
    /// Покрытие вместо равенства: пока уже заказанный прямоугольник содержит
    /// нужный, новый запрос не нужен — данные и так едут. Шагнули за его край
    /// — тогда заказываем заново.
    ///
    /// Выполненный запрос накрывает область так же, как идущий: клетки круга
    /// в нём уже у клиента, а новые — за кругом — привезёт переезд круга или
    /// раскрытие кромки тумана после копки, не повторный заказ.
    public bool ShouldQueueTerrainRegion(string currentWorldCodeName, string targetWorldCodeName, RectInt region)
    {
        if (currentWorldCodeName != targetWorldCodeName || region.width <= 0 || region.height <= 0)
        {
            return false;
        }

        if (_requestedTerrainRegion is not { } requested)
        {
            return true;
        }

        return !Covers(requested, region);
    }

    private static bool Covers(RectInt outer, RectInt inner) =>
        inner.xMin >= outer.xMin && inner.xMax <= outer.xMax &&
        inner.yMin >= outer.yMin && inner.yMax <= outer.yMax;

    public CancellationTokenSource BeginTerrainRequest(RectInt region)
    {
        var request = new CancellationTokenSource();
        DummyRequestCoordinator.ReplaceRequest(ref _terrainRequestCancellation, request);
        _requestedTerrainRegion = region;
        return request;
    }

    public void FinishTerrainRequest(CancellationTokenSource request, bool completed)
    {
        if (DummyRequestCoordinator.TryCompleteRequest(ref _terrainRequestCancellation, request) && !completed)
        {
            _requestedTerrainRegion = null;
        }
    }

    /// <summary>
    /// Заказ окна террейна: дослать новые клетки круга в прямоугольнике заказа.
    /// Круга ещё не было — стартовую отправку отменили, — его центром ставится
    /// игрок.
    /// </summary>
    public async UniTask SendTerrainRegionAsync(
        LayerLease lease,
        string currentWorldCodeName,
        string worldCodeName,
        RectInt region,
        Vector2Int playerCell,
        Action<ServerPacket> sendPacket,
        CancellationToken cancellationToken)
    {
        if (currentWorldCodeName != worldCodeName)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!_residency.HasSynced)
        {
            _residency.CompleteSync(playerCell.x, playerCell.y);
        }

        await DummyMapStreamer.DeliverAsync(
            lease.Layer,
            _residency,
            region,
            ResidencyCircle,
            sendPacket,
            cancellationToken);
    }

    /// <summary>
    /// Копка открыла породе с туманом кромку: дослать клиенту клетки области,
    /// что были навсегда чёрными. Нечего раскрывать, пока круг не приезжал.
    /// </summary>
    public async UniTask SendFogRevealAsync(
        LayerLease lease,
        RectInt region,
        Action<ServerPacket> sendPacket,
        CancellationToken cancellationToken)
    {
        if (!_residency.HasSynced)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await DummyMapStreamer.DeliverAsync(
            lease.Layer,
            _residency,
            region,
            ResidencyCircle,
            sendPacket,
            cancellationToken,
            reconsiderDark: true);
    }

    /// <summary>
    /// Кругу пора переехать: игрок ушёл от его центра дальше шага переезда.
    /// </summary>
    public bool NeedsStreaming(int playerX, int playerY) =>
        _residency.NeedsSync(playerX, playerY);

    public CancellationTokenSource BeginStreamingRequest(CancellationToken parentToken)
    {
        CancellationTokenSource requestCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        DummyRequestCoordinator.ReplaceRequest(ref _activeStreamingRequest, requestCancellation);
        return requestCancellation;
    }

    public void FinishStreamingRequest(CancellationTokenSource requestCancellation)
    {
        DummyRequestCoordinator.TryCompleteRequest(ref _activeStreamingRequest, requestCancellation);
    }

    /// <summary>
    /// Перевезти круг прогруза в (<paramref name="playerX"/>, <paramref name="playerY"/>):
    /// клиент получает все новые клетки круга — всё видимое в нём, что ещё не
    /// отправлено.
    /// </summary>
    public async UniTask SendChunksAroundAsync(
        LayerLease lease,
        string currentWorldCodeName,
        string worldCodeName,
        int playerX,
        int playerY,
        Action<ServerPacket> sendPacket,
        CancellationToken cancellationToken)
    {
        if (currentWorldCodeName != worldCodeName)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!_residency.NeedsSync(playerX, playerY))
        {
            return;
        }

        var circle = new WorldLoadCircle(new Vector2Int(playerX, playerY), WorldLoadPolicy.RadiusCells);
        await DummyMapStreamer.DeliverAsync(
            lease.Layer,
            _residency,
            DummyMapStreamer.CircleRegion(circle),
            circle,
            sendPacket,
            cancellationToken);

        // Центр переезжает только вслед за отправкой: отменённый переезд
        // остаётся нужным, и следующий шаг игрока его повторит.
        _residency.RetainAround(circle, lease.Layer.ChunkSize, lease.Layer.HeightChunks);
        _residency.CompleteSync(playerX, playerY);
    }

    public async UniTask<bool> EnsureCellAvailableAsync(
        LayerLease lease,
        ushort serverX,
        ushort serverY,
        Func<bool> isDisposed,
        CancellationToken cancellationToken)
    {
        IWorldLayer<CellType> layer = lease.Layer;
        int chunkIndex = (serverY / layer.ChunkSize) + ((serverX / layer.ChunkSize) * layer.HeightChunks);
        ChunkReadResult<CellType> result = layer.ReadChunk(chunkIndex, touchLRU: true);
        while (result.Status == ChunkReadStatus.Loading)
        {
            if (isDisposed())
            {
                return false;
            }

            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            result = layer.ReadChunk(chunkIndex, touchLRU: true);
        }

        return result.Status == ChunkReadStatus.Available && !isDisposed();
    }

    private WorldLoadCircle ResidencyCircle =>
        new(_residency.SyncCenter, WorldLoadPolicy.RadiusCells);
}
