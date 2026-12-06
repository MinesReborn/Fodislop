#nullable enable

namespace Kern.Core.Models;

/// <summary>
/// Геометрия превью боевого применения предмета из каталога предметов
/// (<c>ItemCatalogPacket</c>, блок эффекта): круг поражения, граница квадрата
/// итерации и дистанция его центра от игрока по взгляду. У предметов без
/// боевого применения (обычные паки) эффекта нет.
/// </summary>
public readonly record struct ItemEffect(
    float RadiusCells,
    int DiffCells,
    int CenterDistance);

/// <summary>
/// Данные превью установки предмета из каталога предметов
/// (<c>ItemCatalogPacket</c>): размер сетки футпринта (DX = ширина,
/// DY = высота), дистанция якорной клетки от игрока по взгляду и якорь
/// внутри сетки (AnchorX/AnchorY). Голограмма — канвас арта ровно DX×DY
/// клеток с контентом на клетках футпринта; клиент прикладывает его углом
/// в <c>якорь − (AnchorX, AnchorY)</c>. Признак неустанавливаемого
/// предмета — нулевая геометрия (серверная конвенция); эффект при этом
/// может быть (бомбы ставятся в клетку перед игроком).
/// </summary>
public readonly record struct ItemPlacement(
    int GridWidth,
    int GridHeight,
    int AnchorDistance,
    int AnchorX,
    int AnchorY,
    ItemEffect? Effect)
{
    public bool IsPlaceable => GridWidth > 0 && GridHeight > 0;

    /// <summary>Дистанция центра превью от игрока: у ставящихся предметов это якорная клетка, у бомб — клетка перед игроком.</summary>
    public int EffectCenterDistance => IsPlaceable ? AnchorDistance : Effect?.CenterDistance ?? 0;
}
