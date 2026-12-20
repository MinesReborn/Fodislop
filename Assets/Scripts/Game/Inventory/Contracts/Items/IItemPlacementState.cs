#nullable enable

using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Core.Interfaces;

/// <summary>
/// Последние полученные от сервера данные превью по типу предмета: якорь
/// установки и параметры круга поражения. Наполняются процессором пакета
/// выбора (<c>SelectItemPacket</c>, в момент выбора предмета); потребитель —
/// превью установки (голограмма). Записи идемпотентны и полны, поэтому
/// состояние всегда актуально.
/// </summary>
public interface IItemPlacementState
{
    void Apply(ItemType item, ItemPlacement placement);

    bool TryGet(ItemType item, out ItemPlacement placement);
}
