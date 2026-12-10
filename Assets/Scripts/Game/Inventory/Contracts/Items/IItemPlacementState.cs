#nullable enable

using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Core.Interfaces;

/// <summary>
/// Последние полученные от сервера данные превью по типу предмета: якорь
/// установки и параметры круга поражения. Наполняются процессором каталога
/// предметов (<c>ItemCatalogPacket</c>, один раз при входе в мир); потребитель
/// — превью установки (голограмма), кольцо установленной пушки и карта.
/// Записи каталога идемпотентны и полны, поэтому состояние всегда актуально.
/// </summary>
public interface IItemPlacementState
{
    void Apply(ItemType item, ItemPlacement placement);

    bool TryGet(ItemType item, out ItemPlacement placement);
}
