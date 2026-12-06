#nullable enable

using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Core.Interfaces;

/// <summary>
/// Последняя полученная от сервера геометрия установки по типу предмета.
/// Наполняется процессором <c>SelectItemPacket</c>; потребитель — превью
/// установки (голограмма). Сервер отвечает на каждый выбор заново, поэтому
/// запись всегда соответствует последнему выбору этого предмета.
/// </summary>
public interface IItemPlacementState
{
    void Apply(ItemType item, ItemPlacement placement);

    bool TryGet(ItemType item, out ItemPlacement placement);
}
