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
/// The legacy <c>SelectItemPacket</c> carries selection metadata only (name,
/// description); placement geometry and the effect block (anchor, radius)
/// arrive once per world entry in <see cref="ItemCatalogPacket"/> and are
/// stored in <see cref="IItemPlacementState"/> for the placement hologram.
/// </summary>
public sealed class InventoryProcessor :
    IPacketProcessor<InventoryPacket>,
    IPacketProcessor<SelectItemPacket>,
    IPacketProcessor<ItemCatalogPacket>,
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
        // Legacy-формат: только метаданные выбора; якорь и радиус эффекта
        // приходят каталогом при входе в мир.
        _model.ApplyItemMetadata(packet.Item, packet.Name, packet.Description);
    }

    public void Process(ItemCatalogPacket packet)
    {
        // Каталог при входе в мир: метаданные, якорь установки и параметры
        // круга поражения всех типов сразу — радиусы голограмм и установленных
        // пушек известны до всякого выбора.
        foreach (ItemMetadataEntry entry in packet.Items)
        {
            _model.ApplyItemMetadata(entry.Item, entry.Name, entry.Description);
            _placements.Apply(entry.Item, ToPlacement(entry));
        }
    }

    public void Process(DeselectItemPacket packet) =>
        _model.ClearSelection();

    /// <summary>
    /// Запись каталога в модель превью. Признак неустанавливаемого предмета —
    /// нулевая геометрия; признак эффекта — ненулевой радиус (в полуклетках):
    /// за нулём блок эффекта на проводе не пишется.
    /// </summary>
    private static ItemPlacement ToPlacement(ItemMetadataEntry entry) => new(
        entry.DX,
        entry.DY,
        entry.Distance,
        entry.AnchorX,
        entry.AnchorY,
        entry.RadiusHalfCells > 0
            ? new ItemEffect(entry.RadiusHalfCells * 0.5f, entry.DiffCells, entry.CenterDistance)
            : null);
}
