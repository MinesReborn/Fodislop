#nullable enable

using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.UI.Map;
using MinesServer.Data;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.UI;

[TestFixture]
public sealed class MapPlacesTests
{
    private const string Fallback = "Метка {0}";

    [Test]
    public void Add_AssignsSequentialIdsAndRaisesChanged()
    {
        var marks = new MapMarks();
        int raised = 0;
        marks.Changed += () => raised++;

        MapMark first = marks.Add(10, 20, "База", 2, "Метка");
        MapMark second = marks.Add(30, 40, "  ", 99, "Запас");

        Assert.That(first.Id, Is.EqualTo(1));
        Assert.That(second.Id, Is.EqualTo(2));
        Assert.That(second.Name, Is.EqualTo("Запас"), "Пустое имя заменяется запасным.");
        Assert.That(second.ColorIndex, Is.EqualTo(MapMarks.PaletteSize - 1), "Цвет вне палитры обрезается.");
        Assert.That(marks.Marks, Has.Count.EqualTo(2));
        Assert.That(raised, Is.EqualTo(2));
    }

    [Test]
    public void RenameSetColorMove_RaiseChangedOnce_OnlyWhenValueChanges()
    {
        var marks = new MapMarks();
        MapMark mark = marks.Add(1, 1, "Имя", 0, Fallback);
        int raised = 0;
        marks.Changed += () => raised++;

        marks.Rename(mark.Id, "Имя");
        marks.Rename(mark.Id, "   ");
        marks.SetColor(mark.Id, 0);
        marks.Move(mark.Id, 1, 1);
        Assert.That(raised, Is.Zero, "Без изменения значения событие не поднимается.");

        marks.Rename(mark.Id, " Новое ");
        marks.SetColor(mark.Id, 3);
        marks.Move(mark.Id, 7, 9);

        MapMark stored = marks.Find(mark.Id)!;
        Assert.That(stored.Name, Is.EqualTo("Новое"), "Имя обрезается по краям.");
        Assert.That(stored.ColorIndex, Is.EqualTo(3));
        Assert.That((stored.X, stored.Y), Is.EqualTo((7, 9)));
        Assert.That(raised, Is.EqualTo(3));
    }

    [Test]
    public void Remove_UnknownId_ReturnsFalseAndKeepsList()
    {
        var marks = new MapMarks();
        marks.Add(1, 1, "A", 0, Fallback);

        Assert.That(marks.Remove(999), Is.False);
        Assert.That(marks.Marks, Has.Count.EqualTo(1));
        Assert.That(marks.Remove(1), Is.True);
        Assert.That(marks.Marks, Is.Empty);
    }

    [Test]
    public void Load_ReissuesIds_FillsEmptyNames_AndCapsTheCount()
    {
        var marks = new MapMarks();
        var saved = new List<MapMark> { new(41, 5, 6, "", 1), new(7, 8, 9, "Сохранённая", 250) };
        for (int i = 0; i < MapMarks.MaxMarks; i++)
        {
            saved.Add(new MapMark(i, i, i, "x", 0));
        }

        marks.Load(saved, Fallback);

        Assert.That(marks.Marks, Has.Count.EqualTo(MapMarks.MaxMarks));
        Assert.That(marks.Marks[0].Id, Is.EqualTo(1), "Идентификаторы выдаются заново.");
        Assert.That(marks.Marks[0].Name, Is.EqualTo("Метка 1"));
        Assert.That(marks.Marks[1].Name, Is.EqualTo("Сохранённая"));
        Assert.That(marks.Marks[1].ColorIndex, Is.EqualTo(MapMarks.PaletteSize - 1));
    }

    [Test]
    public void Layers_ChangeRaisesOnce_AndOnlyWhenTheSetChanges()
    {
        var places = new MapPlacesState();
        int raised = 0;
        places.LayersChanged += () => raised++;

        Assert.That(places.IsVisible(MapLayers.Marks), Is.True, "По умолчанию включены все слои.");

        places.SetLayers(MapLayers.All);
        Assert.That(raised, Is.Zero, "Тот же набор слоёв событие не поднимает.");

        places.SetLayers(MapLayers.All & ~MapLayers.TeleportLines);
        Assert.That(raised, Is.EqualTo(1));
        Assert.That(places.IsVisible(MapLayers.TeleportLines), Is.False);
        Assert.That(places.IsVisible(MapLayers.GunRadii), Is.True);
    }

    [Test]
    public void PanelPointToCell_RoundTripsWithServerCellCenter()
    {
        var view = new MapProjection.MapView(centerX: 1200f, centerY: 700f, cellsPerPixel: 0.5f, texWidth: 960, texHeight: 540);

        foreach (Vector2Int cell in new[] { new Vector2Int(1200, 700), new Vector2Int(1301, 640), new Vector2Int(955, 979) })
        {
            Vector2 panel = MapProjection.ServerCellCenterToPanel(cell.x, cell.y, view, panelWidth: 1920f, panelHeight: 1080f);

            Assert.That(MapProjection.PanelPointToCell(panel, view, 1920f, 1080f), Is.EqualTo(cell));
        }
    }

    [Test]
    public void PanelPointToCell_OutsidePanel_IsNull()
    {
        var view = new MapProjection.MapView(0f, 0f, 1f, 100, 100);

        Assert.That(MapProjection.PanelPointToCell(new Vector2(-1f, 10f), view, 200f, 200f), Is.Null);
        Assert.That(MapProjection.PanelPointToCell(new Vector2(200f, 10f), view, 200f, 200f), Is.Null);
        Assert.That(MapProjection.PanelPointToCell(new Vector2(10f, 200f), view, 200f, 200f), Is.Null);
        Assert.That(MapProjection.PanelPointToCell(new Vector2(10f, 10f), default, 200f, 200f), Is.Null, "Невалидный вид не даёт клетки.");
    }

    [Test]
    public void IsCircleVisibleOnPanel_TrueWhenAnyPartIsOnScreen()
    {
        var view = new MapProjection.MapView(500f, 500f, 1f, 100, 100);

        // Вид: клетки 450..550 по обеим осям. Пушка за краем, круг на 20 клеток задевает поле.
        Assert.That(MapProjection.IsCircleVisibleOnPanel(new Vector2Int(545, 500), 20f, view, 1000f, 1000f), Is.True);
        Assert.That(MapProjection.IsCircleVisibleOnPanel(new Vector2Int(600, 500), 20f, view, 1000f, 1000f), Is.False, "Дальше радиуса от края — не виден.");
        Assert.That(MapProjection.IsCircleVisibleOnPanel(new Vector2Int(500, 500), 20f, view, 1000f, 1000f), Is.True);
    }

    [TestCase(BuildingType.Resp, BuildingMarkKind.Respawn)]
    [TestCase(BuildingType.Teleport, BuildingMarkKind.Teleport)]
    [TestCase(BuildingType.Gun, BuildingMarkKind.Gun)]
    [TestCase(BuildingType.Market, BuildingMarkKind.Market)]
    [TestCase(BuildingType.Storage, BuildingMarkKind.Storage)]
    [TestCase(BuildingType.Craft, BuildingMarkKind.Craft)]
    [TestCase(BuildingType.BombShop, BuildingMarkKind.BombShop)]
    [TestCase(BuildingType.Up, BuildingMarkKind.Upgrade)]
    [TestCase(BuildingType.Science, BuildingMarkKind.Science)]
    [TestCase(BuildingType.Observatory, BuildingMarkKind.Observatory)]
    [TestCase(BuildingType.Jobs, BuildingMarkKind.WorkCenter)]
    [TestCase(BuildingType.Beacon, BuildingMarkKind.Beacon)]
    [TestCase(BuildingType.Clans, BuildingMarkKind.Clan)]
    [TestCase(BuildingType.None, BuildingMarkKind.None)]
    [TestCase(BuildingType.Port, BuildingMarkKind.Other)]
    [TestCase(BuildingType.Bomb, BuildingMarkKind.Other)]
    [TestCase(BuildingType.Sign, BuildingMarkKind.Other)]
    public void KindOf_MapsServerBuildingType(BuildingType type, BuildingMarkKind expected)
    {
        Assert.That(MapBuildingGeometry.KindOf(type), Is.EqualTo(expected));
    }

    [Test]
    public void TeleportLines_ConnectChargedTeleportsWithinTripRadius_EachPairOnce()
    {
        List<KnownBuilding> buildings = new()
        {
            new(new Vector2Int(0, 0), BuildingType.Teleport, 1, 0),
            new(new Vector2Int(500, 500), BuildingType.Teleport, 1, 0),
            new(new Vector2Int(1000, 0), BuildingType.Teleport, 1, 0),
            new(new Vector2Int(1001, 0), BuildingType.Teleport, 1, 0),
            new(new Vector2Int(0, 0), BuildingType.Gun, 1, 0),
        };
        var lines = new List<(Vector2Int A, Vector2Int B)>();

        int count = MapBuildingGeometry.CollectTeleportLines(buildings, lines);

        // 0:0–500:500, 0:0–1000:0 и 1000:0–1001:0; 0:0–1001:0 за радиусом (1001 > 1000).
        Assert.That(count, Is.EqualTo(3));
        Assert.That(lines, Has.Member((new Vector2Int(0, 0), new Vector2Int(500, 500))));
        Assert.That(lines, Has.Member((new Vector2Int(0, 0), new Vector2Int(1000, 0))));
        Assert.That(lines, Has.Member((new Vector2Int(1000, 0), new Vector2Int(1001, 0))));
        Assert.That(lines, Has.No.Member((new Vector2Int(0, 0), new Vector2Int(1001, 0))));
    }

    [Test]
    public void TeleportLines_SkipUnchargedTeleports_AndCapTheCount()
    {
        List<KnownBuilding> buildings = new()
        {
            new(new Vector2Int(0, 0), BuildingType.Teleport, 0, 0),
            new(new Vector2Int(10, 0), BuildingType.Teleport, 1, 0),
        };
        var lines = new List<(Vector2Int A, Vector2Int B)>();

        Assert.That(MapBuildingGeometry.CollectTeleportLines(buildings, lines), Is.Zero, "Разряженный телепорт линий не даёт.");

        buildings.Clear();
        for (int i = 0; i < 40; i++)
        {
            buildings.Add(new KnownBuilding(new Vector2Int(i * 10, 0), BuildingType.Teleport, 1, 0));
        }

        int count = MapBuildingGeometry.CollectTeleportLines(buildings, lines);
        Assert.That(count, Is.EqualTo(MapBuildingGeometry.MaxTeleportLines), "40 точек дают 780 пар — обрезано до предела.");
        Assert.That(lines.Count, Is.EqualTo(count));
    }

    [Test]
    public void IsInsideGunRadius_MatchesServerCircle()
    {
        Vector2Int gun = new(100, 100);

        Assert.That(MapBuildingGeometry.IsInsideGunRadius(new Vector2Int(120, 100), gun), Is.True, "На границе.");
        Assert.That(MapBuildingGeometry.IsInsideGunRadius(new Vector2Int(121, 100), gun), Is.False, "За границей.");
        Assert.That(MapBuildingGeometry.IsInsideGunRadius(new Vector2Int(114, 114), gun), Is.True, "14² + 14² = 392 ≤ 400.");
        Assert.That(MapBuildingGeometry.IsInsideGunRadius(new Vector2Int(115, 115), gun), Is.False, "15² + 15² = 450 > 400.");
    }

    [Test]
    public void SegmentIntersectsRect_CullsLinesOutsideTheView()
    {
        Rect view = new Rect(0f, 0f, 100f, 100f);

        Assert.That(MapBuildingGeometry.SegmentIntersectsRect(new Vector2(10f, 10f), new Vector2(90f, 90f), view), Is.True, "Внутри.");
        Assert.That(MapBuildingGeometry.SegmentIntersectsRect(new Vector2(-50f, 50f), new Vector2(150f, 50f), view), Is.True, "Пересекает насквозь.");
        Assert.That(MapBuildingGeometry.SegmentIntersectsRect(new Vector2(-80f, -80f), new Vector2(-20f, -20f), view), Is.False, "Вне поля.");
        Assert.That(MapBuildingGeometry.SegmentIntersectsRect(new Vector2(200f, 10f), new Vector2(300f, 10f), view), Is.False, "Правее поля.");
    }
}
