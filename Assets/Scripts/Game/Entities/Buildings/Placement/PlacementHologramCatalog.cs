#nullable enable

using UnityEngine;
using MinesServer.Data;

namespace Kern.Game.Entities.Buildings.Placement;

/// <summary>
/// Конфигурация превью установки (голограмм): что рисовать для выбранного
/// предмета и с какими параметрами.
/// Радиусы — константы клиента: в протоколе поля радиуса нет. Значения сняты
/// с серверной симуляции NewMinesServer: Gun.cs — дальность поражения
/// 20 клеток (dx²+dy² &gt; 20·20); Inventory.cs — IterateCircle(3, 3.5f) у
/// плазменной бомбы, IterateCircle(1, 2) у протонной, IterateCircle(9, 9.5f)
/// у разряда; центр взрыва — CapCoords(DirectionalCoords(entity, dir)),
/// то есть клетка прямо перед игроком.
/// </summary>
    /// <remarks>
    /// Конвенция арта спрайтов-голограмм (сервер, assets/Visual/Holograms/
    /// {ItemType}Holo.png): арт отцентрован по своему контенту в канвасе; клетки
    /// дорог прозрачны: голограмма показывает стены, углы и двери, дорогу пака
    /// не подсвечивает. Позицию задает клиент: центр контента совмещается с
    /// центром bbox клеток тела, поэтому чётные по размеру здания (Resp, Clans,
    /// Up, Storage) автоматически получают полуклеточное смещение
    /// (<see cref="PlacementHologramController.GetArtOffset"/>).
    /// </remarks>
internal static class PlacementHologramCatalog
{
    public const float GunRadiusCells = 20f;
    public const float PlasmBombRadiusCells = 3.5f;
    public const float ProtonBombRadiusCells = 2f;
    public const float RazBombRadiusCells = 9.5f;

    /// <summary>Бомба кладётся в клетку прямо перед игроком (CapCoords).</summary>
    public const int BombCenterDistanceCells = 1;

    public const string HologramAssetFolder = "Visual/Holograms/";

    public const float SpriteAlpha = 0.85f;
    public const float OutlineWidthUnits = 0.12f;
    // Заливка сильно прозрачная: сквозь закрашенные клетки должно быть видно
    // Terrain, здания и роботов (запрос пользователя после веера-круга).
    public static readonly Color FillColor = new(0.15f, 0.9f, 0.25f, 0.01f);
    public static readonly Color OutlineColor = new(0.35f, 1f, 0.45f, 0.85f);
    public static readonly Color CellFallbackColor = new(0.55f, 1f, 0.35f, 0.35f);

    public enum HologramKind
    {
        /// <summary>Превью не показывается.</summary>
        None,

        /// <summary>Спрайт здания, пока спрайта нет — клеточный фолбэк.</summary>
        Building,

        /// <summary>Только круг радиуса (бомбы).</summary>
        Radius,

        /// <summary>Спрайт здания плюс круг радиуса поражения (пушка).</summary>
        BuildingWithRadius,
    }

    public static HologramKind GetKind(ItemType item) => item switch
    {
        ItemType.PlasmBomb or ItemType.ProtonBomb or ItemType.RazBomb => HologramKind.Radius,
        ItemType.Gun => HologramKind.BuildingWithRadius,
        _ => HologramKind.Building,
    };

    public static float GetRadiusCells(ItemType item) => item switch
    {
        ItemType.PlasmBomb => PlasmBombRadiusCells,
        ItemType.ProtonBomb => ProtonBombRadiusCells,
        ItemType.RazBomb => RazBombRadiusCells,
        ItemType.Gun => GunRadiusCells,
        _ => 0f,
    };

    /// <summary>
    /// Геометрия затронутых клеток для заливки голограммы — точная копия
    /// серверных циклов: квадрат ±diff клеток, внутри остаются клетки с
    /// целым dx²+dy² ≤ radius² (Inventory.IterateCircle у бомб, у пушки
    /// Gun.cs — dx²+dy² ≤ 20·20 без квадратной границы, то есть diff = 20).
    /// </summary>
    public static (int DiffCells, float RadiusCells) GetRadiusGeometry(ItemType item) => item switch
    {
        ItemType.PlasmBomb => (3, PlasmBombRadiusCells),
        ItemType.ProtonBomb => (1, ProtonBombRadiusCells),
        ItemType.RazBomb => (9, RazBombRadiusCells),
        ItemType.Gun => (20, GunRadiusCells),
        _ => (0, 0f),
    };

    public static string GetHologramAssetName(ItemType item) =>
        $"{HologramAssetFolder}{item}Holo.png";
}
