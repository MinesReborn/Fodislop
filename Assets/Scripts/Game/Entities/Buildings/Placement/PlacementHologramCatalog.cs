#nullable enable

using System.Collections.Generic;
using UnityEngine;
using MinesServer.Data;
using Kern.Core.Models;

namespace Kern.Game.Entities.Buildings.Placement;

/// <summary>
/// Конфигурация превью установки (голограмм): представление — цвета,
/// прозрачности и путь к спрайтам. Данные превью (якорь сетки, радиус,
/// граница квадрата, дистанция центра, вид превью) приходят с сервера
/// каталогом предметов (ItemCatalogPacket) — перечни предметов и числовые
/// радиусы на клиенте не дублируются.
/// </summary>
/// <remarks>
/// Конвенция арта спрайтов-голограмм (сервер, assets/Visual/Holograms/
/// {ItemType}Holo.png): канвас — ровно DX×DY клеток из записи каталога,
/// контент нарисован на клетках футпринта (дороги пака — прозрачны).
/// Позицию задает клиент: канвас прикладывается углом в
/// <c>якорь − (AnchorX, AnchorY)</c>
/// (<see cref="PlacementHologramController.CanvasPosition"/>), поэтому
/// чётные по размеру здания ложатся между центрами клеток ровно так,
/// как нарисованы, без вычисляемых смещений.
/// </remarks>
internal static class PlacementHologramCatalog
{
    public const string HologramAssetFolder = "Visual/Holograms/";

    /// <summary>Обводка радиуса установленной пушки: голубая, только край
    /// клетки (ширина — <see cref="OutlineWidthUnits"/>, как у голограммы).
    /// Значения 0..1 (sRGB): конструктор <c>Color</c> принимает не байты —
    /// записанные в 0..255 значения уезжали за бумажный белый и линии блумила
    /// пирамида как источник света.</summary>
    public static readonly Color GunRadiusOutlineColor = new(94f / 255f, 183f / 255f, 1f, 235f / 255f);

    public const float SpriteAlpha = 0.85f;
    public const float OutlineWidthUnits = 0.12f;
    // Заливка сильно прозрачная: сквозь закрашенные клетки должно быть видно
    // Terrain, здания и роботов (запрос пользователя после веера-круга).
    public static readonly Color FillColor = new(0.15f, 0.9f, 0.25f, 0.01f);
    public static readonly Color OutlineColor = new(0.35f, 1f, 0.45f, 0.85f);

    public enum HologramKind
    {
        /// <summary>Превью не показывается.</summary>
        None,

        /// <summary>Спрайт здания (канвас размером сетки футпринта).</summary>
        Building,

        /// <summary>Только круг радиуса (бомбы).</summary>
        Radius,

        /// <summary>Спрайт здания плюс круг радиуса поражения (пушка).</summary>
        BuildingWithRadius,
    }

    // Вид превью выводится из данных каталога, а не из перечня предметов:
    // спрайт загружен (предмет ставится), эффекта нет — обычный пак; эффекта
    // нет и спрайта нет — превью скрыто; эффект без спрайта — бомба (только
    // круг); эффект вместе со спрайтом — пак с кругом поражения (пушка).
    public static HologramKind GetKind(bool spriteLoaded, ItemEffect? effect) => (spriteLoaded, effect is not null) switch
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
    /// круг радиуса <paramref name="radiusCells"/> (dx²+dy² ≤ radius²).
    /// Перебор ограничен ±⌊radius⌋ — дальше круг не простирается. Клетки вне
    /// карты пропускаются. Общий для голограммы установки и радиуса
    /// размещённой пушки.
    /// </summary>
    public static void CollectRadiusCells(Vector2Int anchorCell, float radiusCells,
        int worldWidth, int worldHeight, List<Vector2Int> result)
    {
        result.Clear();
        float radiusSquared = radiusCells * radiusCells;
        int bound = (int)radiusCells;
        for (int dx = -bound; dx <= bound; dx++)
        {
            for (int dy = -bound; dy <= bound; dy++)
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
