#nullable enable

using System.Linq;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets.Inventory;

namespace Kern.Networking.Processing;

/// <summary>
/// Applies native inventory snapshots to <see cref="IInventoryState"/>.
/// A packet whose <c>Changes</c> contains at least one entry per known item
/// type is an authoritative full snapshot (server sends every type, zeros
/// included); a smaller packet is a partial update and is merged instead.
/// <c>SelectItemPacket</c> carries the full preview data of the selected
/// item (name, description, placement geometry and the effect block) and is
/// stored in <see cref="IItemPlacementState"/> for the placement hologram.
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
        // Пакет выбора несёт полные данные превью выбранного предмета:
        // метаданные, якорь сетки и параметры круга поражения.
        _model.ApplyItemMetadata(packet.Item, packet.Name, packet.Description);
        _placements.Apply(packet.Item, ToPlacement(packet));
    }

    public void Process(DeselectItemPacket packet) =>
        _model.ClearSelection();

    /// <summary>
    /// Запись пакета выбора в модель превью. Признак неустанавливаемого
    /// предмета — нулевая геометрия; признак эффекта — ненулевой радиус
    /// (в полуклетках): за нулём блок эффекта на проводе не пишется, декодер
    /// восстанавливает нули.
    /// </summary>
    private static ItemPlacement ToPlacement(SelectItemPacket packet) => new(
        packet.Distance,
        packet.AnchorX,
        packet.AnchorY,
        packet.RadiusHalfCells > 0
            ? new ItemEffect(packet.RadiusHalfCells * 0.5f, packet.CenterDistance)
            : null);
}
