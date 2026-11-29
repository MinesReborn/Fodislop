#nullable enable

using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Data;

namespace Kern.Game.Inventory;

/// <summary>
/// Хранилище геометрии установки по типу предмета. Записи живут до закрытия
/// сцены: сервер присылает геометрию заново при каждом выборе, устаревание
/// возможно только при реконнекте (известное ограничение).
/// </summary>
public sealed class ItemPlacementState : IItemPlacementState
{
    private readonly Dictionary<ItemType, ItemPlacement> _placements = new();

    public void Apply(ItemType item, ItemPlacement placement)
    {
        _placements[item] = placement;
    }

    public bool TryGet(ItemType item, out ItemPlacement placement)
    {
        return _placements.TryGetValue(item, out placement);
    }
}
