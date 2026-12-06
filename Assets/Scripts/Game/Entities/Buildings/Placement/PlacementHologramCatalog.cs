#nullable enable

using UnityEngine;
using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Game.Entities.Buildings.Placement;

/// <summary>
/// Конфигурация превью установки (голограмм): представление — цвета,
/// прозрачности и путь к спрайтам. Данные поражения (радиус, граница
/// квадрата, дистанция центра, вид превью) приходят с сервера в
/// SelectItemPacket (Placement/Effect из items.json) — перечни предметов
/// и числовые радиусы на клиенте не дублируются.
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
}
