#nullable enable

namespace Kern.Core.Models;

/// <summary>
/// Геометрия превью боевого применения предмета из каталога предметов
/// (<c>ItemCatalogPacket</c>, блок эффекта): круг поражения этого радиуса и
/// дистанция его центра от игрока по взгляду. Граница перебора клеток
/// выводится из радиуса. У предметов без боевого применения (обычные паки)
/// эффекта нет.
/// </summary>
public readonly record struct ItemEffect(
    float RadiusCells,
    int CenterDistance);

/// <summary>
/// Данные превью установки предмета из каталога предметов
/// (<c>ItemCatalogPacket</c>): дистанция якорной клетки от игрока по взгляду
/// и якорь внутри сетки футпринта (AnchorX/AnchorY). Размеры сетки клиент
/// берёт из канваса арта (ровно Width×Height клеток, контент на клетках
/// футпринта), поэтому «предмет ставится» = спрайт-голограмма существует;
/// признак по проводу — Distance = 0. Эффект при этом может быть у предметов
/// и без спрайта (бомбы ставятся в клетку перед игроком).
/// </summary>
public readonly record struct ItemPlacement(
    int AnchorDistance,
    int AnchorX,
    int AnchorY,
    ItemEffect? Effect)
{
    /// <summary>Дистанция центра превью от игрока: у ставящихся предметов это якорная клетка (Distance &gt; 0), у бомб — CenterDistance эффекта.</summary>
    public int EffectCenterDistance => AnchorDistance > 0 ? AnchorDistance : Effect?.CenterDistance ?? 0;
}
