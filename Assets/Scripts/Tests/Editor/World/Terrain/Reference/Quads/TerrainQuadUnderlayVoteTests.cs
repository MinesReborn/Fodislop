#nullable enable

using Kern.World;
using Kern.World.Terrain;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.World;

// Голосование подложки (TerrainQuadBuilder.UnderOf — зеркало
// TerrainTypeUnderVoted шейдера): окружающий пол блока продолжается под
// его краями и углами, как до чистки BackgroundFloodFill. Правило:
// побеждает тип фоновых соседей, встретившийся чаще; при равенстве —
// первый по порядку обхода KERN_TERRAIN_NEIGHBOUR_X/Y.
[TestFixture]
public sealed class TerrainQuadUnderlayVoteTests
{
    private static CellType Vote(
        CellType type,
        CellType left,
        CellType bottomLeft,
        CellType bottom,
        CellType bottomRight,
        CellType right,
        CellType topRight,
        CellType top,
        CellType topLeft) =>
        TerrainQuadBuilder.UnderOf(
            type, left, bottomLeft, bottom, bottomRight, right, topRight, top, topLeft);

    private static CachedCellData Cell(CellType type) => new()
    {
        State = TerrainCellState.Loaded,
        Type = type,
    };

    [Test]
    public void MajorityRoadUnderBlockWins()
    {
        // Пак среди золотой дороги: дорога по краям и углам продолжается
        // подложкой блока.
        CellType under = Vote(
            CellType.BuildingWall,
            CellType.GoldenRoad,
            CellType.GoldenRoad,
            CellType.GoldenRoad,
            CellType.Empty,
            CellType.GoldenRoad,
            CellType.Empty,
            CellType.GoldenRoad,
            CellType.GoldenRoad);
        Assert.That(under, Is.EqualTo(CellType.GoldenRoad));
    }

    [Test]
    public void MajorityFloorBeatsSingleRoad()
    {
        // Дорожных соседей больше (5 против 3) — дорога побеждает грунт.
        CellType under = Vote(
            CellType.Rock,
            CellType.Road,
            CellType.Empty,
            CellType.Road,
            CellType.Road,
            CellType.Road,
            CellType.Empty,
            CellType.Road,
            CellType.Empty);
        Assert.That(under, Is.EqualTo(CellType.Road));
    }

    [Test]
    public void TieGoesToFirstNeighbourInScanOrder()
    {
        // 1:1 — побеждает более ранний в обходе: лево раньше права,
        // лево-низ раньше лево-верха.
        Assert.That(
            Vote(
                CellType.Rock,
                CellType.Road, CellType.Empty, CellType.Empty, CellType.Empty,
                CellType.GoldenRoad, CellType.Empty, CellType.Empty, CellType.Empty),
            Is.EqualTo(CellType.Road));
        Assert.That(
            Vote(
                CellType.Rock,
                CellType.GoldenRoad, CellType.Empty, CellType.Empty, CellType.Empty,
                CellType.Road, CellType.Empty, CellType.Empty, CellType.Empty),
            Is.EqualTo(CellType.GoldenRoad));
        Assert.That(
            Vote(
                CellType.Rock,
                CellType.Empty, CellType.Empty, CellType.GoldenRoad, CellType.Empty,
                CellType.Empty, CellType.Empty, CellType.Road, CellType.Empty),
            Is.EqualTo(CellType.GoldenRoad));
    }

    [Test]
    public void BlockWithoutFloorNeighboursKeepsGlobalUnderlay()
    {
        // Соседи — передний план и незагруженные клетки: никто не голосует.
        CellType under = Vote(
            CellType.BuildingWall,
            CellType.Unloaded, CellType.Unloaded, CellType.Rock, CellType.Unloaded,
            CellType.Rock, CellType.Unloaded, CellType.Rock, CellType.Unloaded);
        Assert.That(under, Is.EqualTo(BlockRegistry.UnderlayType));
    }

    [Test]
    public void UnloadedNeighboursDoNotVote()
    {
        // Один дорожный сосед против кольца незагруженных клеток: дорога —
        // единственный кандидат и выигрывает.
        CellType under = Vote(
            CellType.Rock,
            CellType.Unloaded, CellType.Unloaded, CellType.Unloaded, CellType.Unloaded,
            CellType.Road, CellType.Unloaded, CellType.Unloaded, CellType.Unloaded);
        Assert.That(under, Is.EqualTo(CellType.Road));
    }

    [Test]
    public void BackgroundCellStaysItself()
    {
        // Фон лежит сам на себе: голосование его не затрагивает.
        Assert.That(
            Vote(
                CellType.GoldenRoad,
                CellType.Rock, CellType.Rock, CellType.Rock, CellType.Rock,
                CellType.Rock, CellType.Rock, CellType.Rock, CellType.Rock),
            Is.EqualTo(CellType.GoldenRoad));
    }

    [Test]
    public void UnloadedCellKeepsGlobalUnderlay()
    {
        // У незагруженной клетки фона нет вовсе — как в шейдере.
        Assert.That(
            Vote(
                CellType.Unloaded,
                CellType.Road, CellType.Road, CellType.Road, CellType.Road,
                CellType.Road, CellType.Road, CellType.Road, CellType.Road),
            Is.EqualTo(BlockRegistry.UnderlayType));
    }

    [Test]
    public void CachedCellDataOverloadVotesFromNeighbourTypes()
    {
        CellType under = TerrainQuadBuilder.UnderOf(
            CellType.BuildingWall,
            Cell(CellType.GoldenRoad),
            Cell(CellType.GoldenRoad),
            Cell(CellType.GoldenRoad),
            Cell(CellType.Empty),
            Cell(CellType.GoldenRoad),
            Cell(CellType.Empty),
            Cell(CellType.GoldenRoad),
            Cell(CellType.GoldenRoad));
        Assert.That(under, Is.EqualTo(CellType.GoldenRoad));
    }
}
