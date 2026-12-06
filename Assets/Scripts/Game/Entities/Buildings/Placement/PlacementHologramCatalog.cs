#nullable enable

using System.Collections.Generic;
using UnityEngine;
using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Game.Entities.Buildings.Placement;

/// <summary>
/// Конфигурация превью установки (голограмм): представление — цвета,
/// прозрачности и путь к спрайтам. Данные поражения (радиус, граница
/// квадрата, дистанция центра, вид превью) приходят с сервера в
/// SelectItemPacket — перечни предметов и числовые радиусы на клиенте
/// не дублируются.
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
    public const string HologramAssetFolder = "Visual/Holograms/";

    /// <summary>Обводка радиуса установленной пушки: голубая, только край
    /// клетки (ширина — <see cref="OutlineWidthUnits"/>, как у голограммы).</summary>
    public static readonly Color GunRadiusOutlineColor = new(94, 183, 255, 235);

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

    // Вид превью выводится из данных пакета, а не из перечня предметов:
    // геометрия установки есть, эффекта нет — обычный пак; эффекта нет и
    // геометрии нет — превью скрыто; эффект без геометрии — бомба (только
    // круг); эффект вместе с геометрией — пак с кругом поражения (пушка).
    public static HologramKind GetKind(bool isPlaceable, ItemEffect? effect) => (isPlaceable, effect is not null) switch
    {
        (true, true) => HologramKind.BuildingWithRadius,
        (false, true) => HologramKind.Radius,
        (true, false) => HologramKind.Building,
        _ => HologramKind.None,
    };

    public static string GetHologramAssetName(ItemType item) =>
        $"{HologramAssetFolder}{item}Holo.png";

    /// <summary>
    /// Клетки, затронутые предметом с центром в <paramref name="anchorCell"/> —
    /// точная копия серверных циклов: квадрат ±diff клеток, внутри остаются
    /// клетки с целым dx²+dy² ≤ radius². Клетки вне карты пропускаются.
    /// Общий для голограммы установки и радиуса размещённой пушки.
    /// </summary>
    public static void CollectRadiusCells(Vector2Int anchorCell, int diffCells, float radiusCells,
        int worldWidth, int worldHeight, List<Vector2Int> result)
    {
        result.Clear();
        float radiusSquared = radiusCells * radiusCells;
        for (int dx = -diffCells; dx <= diffCells; dx++)
        {
            for (int dy = -diffCells; dy <= diffCells; dy++)
            {
                if (dx * dx + dy * dy > radiusSquared ||
                    anchorCell.x + dx < 0 || anchorCell.x + dx >= worldWidth ||
                    anchorCell.y + dy < 0 || anchorCell.y + dy >= worldHeight)
                {
                    continue;
                }

                result.Add(new Vector2Int(anchorCell.x + dx, anchorCell.y + dy));
            }
        }
    }
}
