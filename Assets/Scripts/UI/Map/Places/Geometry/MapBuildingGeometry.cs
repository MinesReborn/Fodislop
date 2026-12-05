#nullable enable

using System;
using System.Collections.Generic;
using MinesServer.Data;
using UnityEngine;
using Kern.Core.Interfaces;

namespace Kern.UI.Map;

/// <summary>Категория здания для значка на карте: своя форма и цвет, одно имя категории.</summary>
public enum BuildingMarkKind : byte
{
    None,
    Respawn,
    Teleport,
    Gun,
    Market,
    Storage,
    Craft,
    BombShop,
    Upgrade,
    Science,
    Beacon,
    Clan,
    Observatory,
    WorkCenter,
    Other,
}

/// <summary>
/// Чистая геометрия и классификация слоёв карты мира: какие здания показывать, какими
/// значками, между какими телепортами идут линии, какой радиус у пушки. Без UI — покрыто тестами.
/// </summary>
public static class MapBuildingGeometry
{
    /// <summary>Зона поражения пушки, клетки. Как AGun.ZoneRadius на сервере: круг, dx² + dy² ≤ 20².</summary>
    public const int GunRadiusCells = 20;

    /// <summary>Радиус поездки телепорта, клетки — квадрат по обеим осям. Как ATeleport.TripRadius на сервере.</summary>
    public const int TeleportTripRadiusCells = 1000;

    /// <summary>Не рисуем линий больше: сгусток телепортов превращает карту в паутину.</summary>
    public const int MaxTeleportLines = 400;

    /// <summary>
    /// Категория значка. Имена категорий — как в окне «Мои здания» на сервере
    /// (BuildingsScreen.BuildingInfo). «Прочее» — всё, что не перечислено: на карте это тоже
    /// здание, но отдельного имени не заслуживает.
    /// </summary>
    public static BuildingMarkKind KindOf(BuildingType type) => type switch
    {
        BuildingType.Resp => BuildingMarkKind.Respawn,
        BuildingType.Teleport => BuildingMarkKind.Teleport,
        BuildingType.Gun => BuildingMarkKind.Gun,
        BuildingType.Market => BuildingMarkKind.Market,
        BuildingType.Storage => BuildingMarkKind.Storage,
        BuildingType.Craft => BuildingMarkKind.Craft,
        BuildingType.BombShop => BuildingMarkKind.BombShop,
        BuildingType.Up => BuildingMarkKind.Upgrade,
        BuildingType.Science => BuildingMarkKind.Science,
        BuildingType.Beacon => BuildingMarkKind.Beacon,
        BuildingType.Clans => BuildingMarkKind.Clan,
        BuildingType.Observatory => BuildingMarkKind.Observatory,
        BuildingType.Jobs => BuildingMarkKind.WorkCenter,
        BuildingType.None => BuildingMarkKind.None,
        _ => BuildingMarkKind.Other,
    };

    /// <summary>Заряженный телепорт (variant > 0 — признак заряда в пакете) — только между такими идут линии.</summary>
    public static bool IsChargedTeleport(in KnownBuilding building) =>
        building.Type == BuildingType.Teleport && building.Variant > 0;

    /// <summary>
    /// Пары заряженных телепортов в радиусе поездки друг от друга. Каждая пара — один раз,
    /// порядок пар устойчив (по координатам), число пар ограничено MaxTeleportLines.
    /// </summary>
    public static int CollectTeleportLines(
        IReadOnlyCollection<KnownBuilding> buildings,
        List<(Vector2Int A, Vector2Int B)> result)
    {
        result.Clear();
        List<Vector2Int> teleports = new();
        foreach (KnownBuilding building in buildings)
        {
            if (IsChargedTeleport(building))
            {
                teleports.Add(building.Cell);
            }
        }

        if (teleports.Count < 2)
        {
            return 0;
        }

        teleports.Sort(static (a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        int radius = TeleportTripRadiusCells;
        for (int i = 0; i < teleports.Count && result.Count < MaxTeleportLines; i++)
        {
            Vector2Int a = teleports[i];
            for (int j = i + 1; j < teleports.Count && result.Count < MaxTeleportLines; j++)
            {
                Vector2Int b = teleports[j];
                if (b.x - a.x > radius)
                {
                    // Отсортировано по X: дальше все правее радиуса.
                    break;
                }

                if (Math.Abs(b.y - a.y) <= radius)
                {
                    result.Add((a, b));
                }
            }
        }

        return result.Count;
    }

    /// <summary>Клетка в зоне поражения пушки (круг в клетках).</summary>
    public static bool IsInsideGunRadius(Vector2Int cell, Vector2Int gunCell, int radius = GunRadiusCells)
    {
        int dx = cell.x - gunCell.x;
        int dy = cell.y - gunCell.y;
        return dx * dx + dy * dy <= radius * radius;
    }

    /// <summary>
    /// Пересекает ли отрезок прямоугольник поля (с запасом). Отрезок вне поля не рисуется.
    /// </summary>
    public static bool SegmentIntersectsRect(Vector2 a, Vector2 b, Rect rect)
    {
        if (rect.width <= 0f || rect.height <= 0f)
        {
            return false;
        }

        // Обе точки с одной стороны за одним краем — отрезок поле не пересекает.
        if ((a.x < rect.xMin && b.x < rect.xMin) || (a.x > rect.xMax && b.x > rect.xMax) ||
            (a.y < rect.yMin && b.y < rect.yMin) || (a.y > rect.yMax && b.y > rect.yMax))
        {
            return false;
        }

        // Одна из точек внутри.
        if (rect.Contains(a) || rect.Contains(b))
        {
            return true;
        }

        // Обе снаружи, с разных сторон: отрезок задевает поле, только если пересекает
        // один из четырёх краёв.
        return SegmentsIntersect(a, b, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin)) ||
               SegmentsIntersect(a, b, new Vector2(rect.xMax, rect.yMin), new Vector2(rect.xMax, rect.yMax)) ||
               SegmentsIntersect(a, b, new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax)) ||
               SegmentsIntersect(a, b, new Vector2(rect.xMin, rect.yMax), new Vector2(rect.xMin, rect.yMin));
    }

    private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
    {
        float d1 = Cross(p3, p4, p1);
        float d2 = Cross(p3, p4, p2);
        float d3 = Cross(p1, p2, p3);
        float d4 = Cross(p1, p2, p4);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
               ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    private static float Cross(Vector2 o, Vector2 a, Vector2 b) =>
        (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
}
