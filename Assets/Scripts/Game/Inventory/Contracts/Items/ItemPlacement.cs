#nullable enable

using MinesServer.Data;

namespace Kern.Core.Models;

/// <summary>
/// Геометрия превью боевого применения предмета из серверного
/// <c>SelectItemPacket</c> (блок эффекта): круг поражения, граница квадрата
/// итерации и дистанция его центра от игрока по взгляду. У предметов без
/// боевого применения (обычные паки) эффекта нет.
/// </summary>
public readonly record struct ItemEffect(
    float RadiusCells,
    int DiffCells,
    int CenterDistance);

/// <summary>
/// Геометрия установки предмета из серверного <c>SelectItemPacket</c>:
/// размер сетки футпринта (DX = ширина, DY = высота), дистанция якоря от
/// игрока, смещение якоря внутри сетки (AnchorX/AnchorY) и словарь клеток
/// сетки (<see cref="PlacementCellType"/>, индекс <c>row * GridWidth + column</c>,
/// строка 0 — верхняя). Признак неустанавливаемого предмета — нулевая
/// геометрия и пустой словарь (конвенция сервера, ProtocolInventory);
/// эффект при этом может быть (бомбы ставятся в клетку перед игроком).
/// </summary>
public readonly record struct ItemPlacement(
    int GridWidth,
    int GridHeight,
    int AnchorDistance,
    int AnchorX,
    int AnchorY,
    bool Rotating,
    PlacementCellType[] CellTypes,
    ItemEffect? Effect)
{
    public bool IsPlaceable => GridWidth > 0 && GridHeight > 0;

    /// <summary>Дистанция центра эффекта от игрока: у ставящихся предметов это якорная клетка, у бомб — клетка перед игроком.</summary>
    public int EffectCenterDistance => IsPlaceable ? AnchorDistance : Effect?.CenterDistance ?? 0;
}
