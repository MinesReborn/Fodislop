#nullable enable

namespace Kern.Core.Models;

/// <summary>
/// Геометрия установки предмета из серверного <c>SelectItemPacket</c>:
/// размер сетки футпринта (DX = ширина, DY = высота), дистанция якоря от
/// игрока и плоская битмаска занятых клеток (бит <c>row * GridWidth + column</c>,
/// строка 0 — верхняя). Признак неустанавливаемого предмета — нулевая
/// геометрия и пустая маска (конвенция сервера, ProtocolInventory).
/// </summary>
public readonly record struct ItemPlacement(
    int GridWidth,
    int GridHeight,
    int AnchorDistance,
    bool Rotating,
    bool[] Highlight)
{
    public bool IsPlaceable => GridWidth > 0 && GridHeight > 0;
}
