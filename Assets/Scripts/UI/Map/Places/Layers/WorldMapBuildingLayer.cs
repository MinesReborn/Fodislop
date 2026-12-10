#nullable enable

using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Map;

/// <summary>
/// Векторный слой карты мира поверх картинки (по образу WorldMapGridLayer): значки известных
/// зданий, линии между телепортами и радиусы пушек. Рисуется Painter2D в полном разрешении
/// панели — без текстурных загрузок; линии и круги — только те, что задевают поле.
/// Цвета — токены темы; формы значков — из макета (здание — квадрат, респаун — ромб).
/// </summary>
internal sealed class WorldMapBuildingLayer
{
    private const float MarkerSize = 6f;
    private const float GunRadiusAlpha = 0.55f;
    private const float TeleportLineAlpha = 0.45f;

    // Линии и радиусы — полупрозрачные; цвет типа берётся на каждый знак (MapPlaceColors)
    private static readonly Color s_gunRing = new(
        MapPlaceColors.Gun.r, MapPlaceColors.Gun.g, MapPlaceColors.Gun.b, GunRadiusAlpha);
    private static readonly Color s_line = new(
        MapPlaceColors.Teleport.r, MapPlaceColors.Teleport.g, MapPlaceColors.Teleport.b, TeleportLineAlpha);

    private readonly List<(Vector2Int A, Vector2Int B)> _lines = new();
    private IReadOnlyList<KnownBuilding> _buildings = System.Array.Empty<KnownBuilding>();
    private IItemPlacementState? _placements;
    private MapProjection.MapView _view;
    private MapLayers _layers = MapLayers.All;
    private bool _dirty = true;

    public WorldMapBuildingLayer()
    {
        Element = new VisualElement { name = "WorldMapBuildings", pickingMode = PickingMode.Ignore };
        Element.style.position = Position.Absolute;
        Element.style.left = 0f;
        Element.style.top = 0f;
        Element.style.width = Length.Percent(100f);
        Element.style.height = Length.Percent(100f);
        Element.generateVisualContent += Draw;
    }

    public VisualElement Element { get; }

    /// <summary>Источник геометрии установки (радиус пушки из Effect каталога
    /// предметов); до каталога — константа макета.</summary>
    public void SetPlacements(IItemPlacementState placements)
    {
        _placements = placements;
    }

    /// <summary>Новый снимок известных зданий: линии телепортов пересчитываются, слой перерисовывается.</summary>
    public void SetBuildings(IReadOnlyList<KnownBuilding> buildings)
    {
        _buildings = buildings;
        MapBuildingGeometry.CollectTeleportLines(buildings, _lines);
        _dirty = true;
        Element.MarkDirtyRepaint();
    }

    public void SetLayers(MapLayers layers)
    {
        if (layers == _layers)
        {
            return;
        }

        _layers = layers;
        _dirty = true;
        Element.MarkDirtyRepaint();
    }

    public void SetView(in MapProjection.MapView view)
    {
        if (view.CenterX == _view.CenterX && view.CenterY == _view.CenterY &&
            view.CellsPerPixel == _view.CellsPerPixel && view.TexWidth == _view.TexWidth &&
            view.TexHeight == _view.TexHeight && !_dirty)
        {
            return;
        }

        _view = view;
        _dirty = false;
        Element.MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        Rect r = Element.contentRect;
        bool anything = (_layers & (MapLayers.Buildings | MapLayers.TeleportLines | MapLayers.GunRadii)) != 0;
        if (!anything || !_view.IsValid || r.width <= 0f || r.height <= 0f)
        {
            return;
        }

        Painter2D p = context.painter2D;
        if ((_layers & MapLayers.TeleportLines) != 0)
        {
            DrawTeleportLines(p, r);
        }

        if ((_layers & MapLayers.GunRadii) != 0)
        {
            DrawGunRadii(p, r);
        }

        if ((_layers & MapLayers.Buildings) != 0)
        {
            DrawMarkers(p, r);
        }
    }

    private void DrawTeleportLines(Painter2D p, Rect r)
    {
        Rect view = new Rect(0f, 0f, r.width, r.height);
        p.strokeColor = s_line;
        p.lineWidth = 1f;
        p.lineCap = LineCap.Butt;
        foreach ((Vector2Int a, Vector2Int b) in _lines)
        {
            Vector2 pa = MapProjection.ServerCellCenterToPanel(a.x, a.y, _view, r.width, r.height);
            Vector2 pb = MapProjection.ServerCellCenterToPanel(b.x, b.y, _view, r.width, r.height);
            if (!MapBuildingGeometry.SegmentIntersectsRect(pa, pb, view))
            {
                continue;
            }

            p.BeginPath();
            p.MoveTo(pa);
            p.LineTo(pb);
            p.Stroke();
        }
    }

    private void DrawGunRadii(Painter2D p, Rect r)
    {
        p.strokeColor = s_gunRing;
        p.lineWidth = 1f;
        // Радиус пушки — из Effect каталога предметов. Записи нет, только если
        // каталог ещё не дошёл, — тогда кольца не рисуются: радиус не
        // дублируется константой.
        if (_placements == null ||
            !_placements.TryGet(ItemType.Gun, out ItemPlacement placement) ||
            placement.Effect is not { } effect)
        {
            return;
        }

        float radiusCells = effect.RadiusCells;

        foreach (KnownBuilding building in _buildings)
        {
            if (MapBuildingGeometry.KindOf(building.Type) != BuildingMarkKind.Gun ||
                !MapProjection.IsCircleVisibleOnPanel(building.Cell, radiusCells, _view, r.width, r.height))
            {
                continue;
            }

            Vector2 center = MapProjection.ServerCellCenterToPanel(building.Cell.x, building.Cell.y, _view, r.width, r.height);
            float radius = radiusCells * MapProjection.PanelPixelsPerCell(_view, r.width);
            p.BeginPath();
            p.Arc(center, radius, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
            p.Stroke();
        }
    }

    private void DrawMarkers(Painter2D p, Rect r)
    {
        foreach (KnownBuilding building in _buildings)
        {
            BuildingMarkKind kind = MapBuildingGeometry.KindOf(building.Type);
            if (kind == BuildingMarkKind.None)
            {
                continue;
            }

            Vector2 at = MapProjection.ServerCellCenterToPanel(building.Cell.x, building.Cell.y, _view, r.width, r.height);
            if (at.x < -MarkerSize || at.y < -MarkerSize || at.x > r.width + MarkerSize || at.y > r.height + MarkerSize)
            {
                continue;
            }

            // Форма значка говорит тип: респаун — ромб, телепорт — кольцо, пушка — крест,
            // остальные — квадрат. Цвет — свой на каждый тип (MapPlaceColors);
            // имя — в списке «Места».
            Color32 color = MapPlaceColors.ForBuilding(kind);
            switch (kind)
            {
                case BuildingMarkKind.Respawn:
                    DrawDiamond(p, at, color);
                    break;
                case BuildingMarkKind.Teleport:
                    DrawRing(p, at, color);
                    break;
                case BuildingMarkKind.Gun:
                    DrawCross(p, at, color);
                    break;
                default:
                    DrawSquare(p, at, color);
                    break;
            }
        }
    }

    private static void DrawSquare(Painter2D p, Vector2 at, Color color)
    {
        p.fillColor = color;
        p.BeginPath();
        p.MoveTo(new Vector2(at.x - MarkerSize * 0.5f, at.y - MarkerSize * 0.5f));
        p.LineTo(new Vector2(at.x + MarkerSize * 0.5f, at.y - MarkerSize * 0.5f));
        p.LineTo(new Vector2(at.x + MarkerSize * 0.5f, at.y + MarkerSize * 0.5f));
        p.LineTo(new Vector2(at.x - MarkerSize * 0.5f, at.y + MarkerSize * 0.5f));
        p.ClosePath();
        p.Fill();
    }

    private static void DrawDiamond(Painter2D p, Vector2 at, Color color)
    {
        p.fillColor = color;
        p.BeginPath();
        p.MoveTo(new Vector2(at.x, at.y - MarkerSize * 0.75f));
        p.LineTo(new Vector2(at.x + MarkerSize * 0.75f, at.y));
        p.LineTo(new Vector2(at.x, at.y + MarkerSize * 0.75f));
        p.LineTo(new Vector2(at.x - MarkerSize * 0.75f, at.y));
        p.ClosePath();
        p.Fill();
    }

    private static void DrawRing(Painter2D p, Vector2 at, Color color)
    {
        p.strokeColor = color;
        p.lineWidth = 2f;
        p.BeginPath();
        p.Arc(at, MarkerSize * 0.6f, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
        p.Stroke();
    }

    private static void DrawCross(Painter2D p, Vector2 at, Color color)
    {
        p.strokeColor = color;
        p.lineWidth = 2f;
        const float half = MarkerSize * 0.6f;
        p.BeginPath();
        p.MoveTo(new Vector2(at.x - half, at.y - half));
        p.LineTo(new Vector2(at.x + half, at.y + half));
        p.MoveTo(new Vector2(at.x + half, at.y - half));
        p.LineTo(new Vector2(at.x - half, at.y + half));
        p.Stroke();
    }
}
