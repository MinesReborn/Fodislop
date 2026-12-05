#nullable enable

using System;
using Kern.World.Terrain;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.World;

// Правила соседства клетки: автотайл, кайма, соседи-блоки и расстояние до
// открытого грунта для тумана скалы.
[TestFixture]
public class TerrainCellMaskCalculatorTests
{
    [Test]
    public void CalculateTilingDescriptor_WithoutTileGroup_ReturnsZero()
    {
        var empty = new CachedCellData { HasTileGroup = false, TileGroupId = 0 };
        var neighbor = new CachedCellData { HasTileGroup = true, TileGroupId = 1 };

        int descriptor = TerrainCellMaskCalculator.CalculateTilingDescriptor(
            empty, neighbor, neighbor, neighbor, neighbor, neighbor, neighbor, neighbor, neighbor);

        Assert.AreEqual(0, descriptor);
    }

    [Test]
    public void CalculateCornerSideMask_OnlyForBuildingWall_FlagsCorners()
    {
        var wall = new CachedCellData { Type = CellType.BuildingWall };
        var floor = new CachedCellData { Type = CellType.Empty };
        var corner = new CachedCellData { Type = CellType.BuildingCorner };
        var regular = new CachedCellData { Type = CellType.Rock };

        int emptyCenter = TerrainCellMaskCalculator.CalculateCornerSideMask(floor, corner, corner, corner, corner);
        Assert.AreEqual(0, emptyCenter);

        int allCorners = TerrainCellMaskCalculator.CalculateCornerSideMask(wall, corner, corner, corner, corner);
        Assert.AreEqual(1 | 2 | 4 | 8, allCorners);

        int leftTop = TerrainCellMaskCalculator.CalculateCornerSideMask(wall, corner, regular, corner, regular);
        Assert.AreEqual(1 | 4, leftTop);
    }

    [Test]
    public void CalculateRimMask_OnlyEqualNeighbors_SetBitmask()
    {
        var center = new CachedCellData { ReliefGroup = 5 };
        var equal = new CachedCellData { ReliefGroup = 5 };
        var foreign = new CachedCellData { ReliefGroup = 6 };

        byte allEqual = TerrainCellMaskCalculator.CalculateRimMask(center, equal, equal, equal, equal);
        Assert.AreEqual(1 | 2 | 4 | 8, (int)allEqual);

        byte allForeign = TerrainCellMaskCalculator.CalculateRimMask(center, foreign, foreign, foreign, foreign);
        Assert.AreEqual(0, (int)allForeign);

        byte topAndRight = TerrainCellMaskCalculator.CalculateRimMask(center, equal, foreign, foreign, equal);
        Assert.AreEqual(1 | 8, (int)topAndRight);
    }

    [Test]
    public void CalculateForegroundSidesMask_BlockNeighbor_Sets4NeighborBits()
    {
        var shadow = new CachedCellData { Type = CellType.Rock };
        var empty = new CachedCellData { Type = CellType.Empty };

        byte allShadow = TerrainCellMaskCalculator.CalculateForegroundSidesMask(
            shadow, shadow, shadow, shadow);
        Assert.AreEqual(15, (int)allShadow);

        byte noneShadow = TerrainCellMaskCalculator.CalculateForegroundSidesMask(
            empty, empty, empty, empty);
        Assert.AreEqual(0, (int)noneShadow);

        byte topOnly = TerrainCellMaskCalculator.CalculateForegroundSidesMask(
            shadow, empty, empty, empty);
        Assert.AreEqual(1, (int)topOnly);

        byte leftOnly = TerrainCellMaskCalculator.CalculateForegroundSidesMask(
            empty, shadow, empty, empty);
        Assert.AreEqual(2, (int)leftOnly);

        byte rightOnly = TerrainCellMaskCalculator.CalculateForegroundSidesMask(
            empty, empty, empty, shadow);
        Assert.AreEqual(8, (int)rightOnly);
    }

    // Расстояние угла клетки-тумана до ближайшего открытого грунта в 1/16
    // клетки: у самого грунта ноль, клетка в стороне — зазор между краями.
    [Test]
    public void CalculateFogGroundDistance_OpenGroundBesideTheCell_CountsTheGap()
    {
        var groundOnTheLeft = new GroundMap(
            "RRRRR",
            "RRRRR",
            "R.RRR",
            "RRRRR",
            "RRRRR");

        Assert.AreEqual(0f, GroundDistance(groundOnTheLeft, 2, 2, 0, 0));
        Assert.AreEqual(0f, GroundDistance(groundOnTheLeft, 2, 2, 0, 1));
        Assert.AreEqual(16f, GroundDistance(groundOnTheLeft, 2, 2, 1, 0));
        Assert.AreEqual(16f, GroundDistance(groundOnTheLeft, 2, 2, 1, 1));
    }

    [Test]
    public void CalculateFogGroundDistance_GroundAboveAndDiagonal_CountsTheGap()
    {
        var groundAbove = new GroundMap(
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RR.RR");
        Assert.AreEqual(32f, GroundDistance(groundAbove, 2, 2, 0, 0));
        Assert.AreEqual(16f, GroundDistance(groundAbove, 2, 2, 1, 1));

        var groundDiagonal = new GroundMap(
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRR.R",
            "RRRRR");
        Assert.AreEqual(0f, GroundDistance(groundDiagonal, 2, 2, 1, 1));
        Assert.AreEqual(16f, GroundDistance(groundDiagonal, 2, 2, 1, 0));
        Assert.AreEqual(16f, GroundDistance(groundDiagonal, 2, 2, 0, 1));
        Assert.AreEqual(23f, GroundDistance(groundDiagonal, 2, 2, 0, 0));
    }

    // Из нескольких клеток грунта берётся ближайшая, даже когда она встречается
    // в обходе позже: справа внизу (строка раньше) и по диагонали (строка позже).
    [Test]
    public void CalculateFogGroundDistance_SeveralGroundCells_TakesTheNearest()
    {
        var map = new GroundMap(
            "RRRRR",
            "RRRRR",
            "RRRR.",
            "RRR.R",
            "RRRRR");

        Assert.AreEqual(23f, GroundDistance(map, 2, 2, 0, 0));
        Assert.AreEqual(16f, GroundDistance(map, 2, 2, 1, 0));
        Assert.AreEqual(16f, GroundDistance(map, 2, 2, 0, 1));
        Assert.AreEqual(0f, GroundDistance(map, 2, 2, 1, 1));
    }

    // Дальше 7.75 клеток грунта для тумана нет: предел — 124. Угол на клетку
    // выше видит грунт в семи клетках: 112.
    [Test]
    public void CalculateFogGroundDistance_GroundOutOfReach_IsTheFarLimit()
    {
        var map = new GroundMap(
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RRRRR",
            "RR.RR",
            "RR.RR");

        Assert.AreEqual(124f, GroundDistance(map, 2, 2, 0, 0));
        Assert.AreEqual(112f, GroundDistance(map, 2, 2, 0, 1));
    }

    // Порода без тумана — открытый грунт: туман считается только по красноскалу
    // и черноскалу, и его кромка отстоит от другой породы, как от выкопанного
    // грунта, — к породе туман не подходит вплотную.
    [Test]
    public void CalculateFogGroundDistance_RockWithoutFogIsOpenGround()
    {
        var oreVein = new GroundMap(
            "RRRRR",
            "RxRRR",
            "RxRRR",
            "RxRRR",
            "RRRRR");

        Assert.AreEqual(0f, GroundDistance(oreVein, 2, 2, 0, 0));
        Assert.AreEqual(0f, GroundDistance(oreVein, 2, 2, 0, 1));
        Assert.AreEqual(16f, GroundDistance(oreVein, 2, 2, 1, 0));
        Assert.AreEqual(16f, GroundDistance(oreVein, 2, 2, 1, 1));
    }

    // Стена — грунт: у неё нет clientFog. Незагруженная клетка — не грунт:
    // темнота и есть непрогруженное, и кромку тумана у края прогруза она не
    // рвёт. Остаётся только стена, и ближняя — наискось.
    [Test]
    public void CalculateFogGroundDistance_WallIsOpenGroundAndUnloadedIsNot()
    {
        var map = new GroundMap(
            "RRRRR",
            "RuRRR",
            "RRRRR",
            "RRRwR",
            "RRRRR");

        Assert.AreEqual(23f, GroundDistance(map, 2, 2, 0, 0));
        Assert.AreEqual(16f, GroundDistance(map, 2, 2, 1, 0));
        Assert.AreEqual(16f, GroundDistance(map, 2, 2, 0, 1));
        Assert.AreEqual(0f, GroundDistance(map, 2, 2, 1, 1));
    }

    // Только порода с туманом и незагруженные клетки — далеко: грунта в
    // пределах досягаемости нет.
    [Test]
    public void CalculateFogGroundDistance_OnlyFogRocksAndUnloaded_IsTheFarLimit()
    {
        var map = new GroundMap(
            "buRRb",
            "RbbRR",
            "RRRbu",
            "bRRRb");

        Assert.AreEqual(124f, GroundDistance(map, 0, 0, 0, 0));
        Assert.AreEqual(124f, GroundDistance(map, 0, 0, 1, 1));
        Assert.AreEqual(124f, GroundDistance(map, 3, 3, 0, 0));
        Assert.AreEqual(124f, GroundDistance(map, 3, 3, 1, 1));
    }

    // Дорога — открытый грунт, как и выкопанный грунт.
    [Test]
    public void CalculateFogGroundDistance_RoadIsOpenGround()
    {
        var map = new GroundMap(
            "RRRRR",
            "RRRRR",
            "RrRRR",
            "RRRRR",
            "RRRRR");

        Assert.AreEqual(0f, GroundDistance(map, 2, 2, 0, 0));
    }

    private static float GroundDistance(GroundMap map, int x, int y, int cornerX, int cornerY) =>
        TerrainCellMaskCalculator.CalculateFogGroundDistance(map, map.Width, map.Height, x, y, cornerX, cornerY);

    // Клетки кэша по строкам (нижняя строка первая): . — грунт, r — дорога,
    // R — красноскал, b — черноскал, x — порода без тумана, w — стена,
    // u — незагруженная. Открытый грунт для тумана — всё, кроме R, b и u.
    // Как настоящий кэш, чтение за краем — ошибка: кромка тумана у края кэша
    // строится без чтения за ним.
    private sealed class GroundMap(params string[] rows) : ICachedCellDataProvider
    {
        public int Width => rows[0].Length;

        public int Height => rows.Length;

        public CachedCellInfo GetCell(int x, int y)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            {
                throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) вне {Width}x{Height}");
            }

            return new CachedCellInfo { Type = rows[y][x] switch
            {
                '.' => CellType.Empty,
                'r' => CellType.Road,
                'b' => CellType.BlackRock,
                'R' => CellType.RedRock,
                'w' => CellType.BuildingWall,
                'u' => CellType.Unloaded,
                _ => CellType.Rock,
            } };
        }
    }
}
