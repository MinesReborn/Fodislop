#nullable enable

using System.Linq;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Networking.Server.Packets.Inventory;

namespace Kern.Networking.Processing;

/// <summary>
/// Applies native inventory snapshots to <see cref="IInventoryState"/>.
/// A packet whose <c>Changes</c> contains at least one entry per known item
/// type is an authoritative full snapshot (server sends every type, zeros
/// included); a smaller packet is a partial update and is merged instead.
/// The server's metadata packet is keyed by <see cref="SelectItemPacket.Item"/>,
/// not by a client slot, so it is applied directly to that type, and its
/// placement geometry (DX/DY/Distance/Rotating/Highlight) is stored in
/// <see cref="IItemPlacementState"/> for the placement hologram.
/// </summary>
public sealed class InventoryProcessor :
    IPacketProcessor<InventoryPacket>,
    IPacketProcessor<SelectItemPacket>,
    IPacketProcessor<DeselectItemPacket>,
    IBatchAwareProcessor
{
    private readonly IInventoryState _model;
    private readonly IItemPlacementState _placements;
    private readonly IItemCatalog _catalog;
    public InventoryProcessor(IInventoryState model, IItemPlacementState placements, IItemCatalog catalog)
    {
        _model = model;
        _placements = placements;
        _catalog = catalog;
        _knownTypeCount = _catalog.AllTypes.Count();
        _batchModel = _model as IBatchAwareProcessor;
    }

    private readonly int _knownTypeCount;
    private readonly IBatchAwareProcessor? _batchModel;

    public void BeginBatch() => _batchModel?.BeginBatch();

    public void EndBatch() => _batchModel?.EndBatch();

    public void Process(InventoryPacket packet)
    {
        if (packet.Changes.Count >= _knownTypeCount)
        {
            _model.ApplyFullSnapshot(packet.Changes);
            return;
        }

        _model.MergeChanges(packet.Changes);
    }

    public void Process(SelectItemPacket packet)
    {
        _model.ApplyItemMetadata(packet.Item, packet.Name, packet.Description);
        _placements.Apply(packet.Item, ToPlacement(packet));
    }

    public void Process(DeselectItemPacket packet) =>
        _model.ClearSelection();

    /// <summary>
    /// BitArray из пакета при кодировании дополняется до кратности 32 бит,
    /// поэтому маску обрезаем до заявленной сетки DX*DY (индекс бита —
    /// <c>row * DX + column</c>, конвенция сервера).
    /// </summary>
    private static ItemPlacement ToPlacement(SelectItemPacket packet)
    {
        int cellCount = packet.DX * packet.DY;
        bool[] highlight = new bool[cellCount];
        for (int i = 0; i < cellCount && i < packet.Highlight.Length; i++)
        {
            highlight[i] = packet.Highlight[i];
        }

        return new ItemPlacement(packet.DX, packet.DY, packet.Distance, packet.Rotating, highlight);
    }
}
