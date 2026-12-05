#nullable enable

using System;
using Kern.Networking.Dummy;
using Kern.World.Terrain;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.Networking;

// Какие клетки породы с туманом клиенту нужны, чтобы кромка тумана была
// целой, — а какие навсегда чёрные, и их можно не отправлять.
[TestFixture]
public sealed class RockFogVisibleCellsTests
{
    private const int ChunkSize = 32;
    private const int Reach = RockFogVisibleCells.ReachCells;
    private const int PaddedSize = ChunkSize + (Reach * 2);

    private static readonly uint[] VisibleRows = new uint[ChunkSize];
    private static readonly byte[] GroundDistance = new byte[PaddedSize * PaddedSize];
    private static readonly int[] Queue = new int[PaddedSize * PaddedSize];

    [Test]
    public void Reach_IsTheVertexSearchReach()
    {
        Assert.That(RockFogVisibleCells.ReachCells, Is.EqualTo(TerrainCellFormat.FogReachCells));
    }

    [Test]
    public void GroundEverywhere_EveryCellIsVisible()
    {
        CellType[] padded = Filled(CellType.Empty);

        Compute(padded);

        AssertRows((_, _) => true);
    }

    // Один грунт в центре чанка: порода видна ровно в пределах досягаемости
    // по Чебышёву — как квадрат поиска вершины.
    [Test]
    public void SingleGround_VisibleExactlyWithinReach()
    {
        CellType[] padded = Filled(CellType.RedRock);
        const int GroundX = 16;
        const int GroundY = 16;
        padded[PaddedIndex(GroundX, GroundY)] = CellType.Empty;

        Compute(padded);

        AssertRows((x, y) => Math.Max(Math.Abs(x - GroundX), Math.Abs(y - GroundY)) <= Reach);
    }

    // Дальше досягаемости — чёрное в любом направлении: вдоль оси, наискось и
    // с двух сторон.
    [Test]
    public void BeyondReach_IsDarkInEveryDirection()
    {
        CellType[] padded = Filled(CellType.BlackRock);
        padded[PaddedIndex(0, 10)] = CellType.Empty;
        padded[PaddedIndex(ChunkSize - 1, 10)] = CellType.Road;

        Compute(padded);

        Assert.That(IsVisible(0, 10), Is.True);
        Assert.That(IsVisible(Reach, 10), Is.True, "ровно на досягаемости");
        Assert.That(IsVisible(Reach + 1, 10), Is.False, "за досягаемостью");
        Assert.That(IsVisible(Reach, 10 + Reach), Is.True, "наискось на досягаемости");
        Assert.That(IsVisible(Reach + 1, 10 + Reach), Is.False);
        Assert.That(IsVisible(ChunkSize - 1 - Reach, 10), Is.True);
        Assert.That(IsVisible(ChunkSize - 2 - Reach, 10), Is.False);
        Assert.That(IsVisible(15, 15), Is.False, "между двумя грунтами, но дальше досягаемости от обоих");
    }

    // Черноскал и красноскал туманятся одинаково; порода без тумана — грунт.
    [Test]
    public void RockWithoutFog_IsGroundForFogRock()
    {
        CellType[] padded = Filled(CellType.RedRock);
        for (int y = 0; y < ChunkSize; y++)
        {
            for (int x = 0; x < ChunkSize; x++)
            {
                if (x < 16)
                {
                    padded[PaddedIndex(x, y)] = CellType.BlackRock;
                }
            }
        }

        padded[PaddedIndex(20, 20)] = CellType.Rock;

        Compute(padded);

        Assert.That(IsVisible(20, 20), Is.True);
        Assert.That(IsVisible(20 - Reach, 20), Is.True);
        Assert.That(IsVisible(19 - Reach, 20), Is.False);
        Assert.That(IsVisible(0, 0), Is.False);
    }

    // Незагруженные клетки на сервере считаются грунтом: что вокруг них
    // клиенту, возможно, понадобится — лучше отправить, чем дыра в кромке.
    [Test]
    public void UnloadedServerCells_CountAsGround()
    {
        CellType[] padded = Filled(CellType.RedRock);
        padded[PaddedIndex(10, 10)] = CellType.Unloaded;

        Compute(padded);

        Assert.That(IsVisible(10 + Reach, 10), Is.True);
        Assert.That(IsVisible(11 + Reach, 10), Is.False);
    }

    // Согласие с клиентом (TerrainCellMaskCalculator — зеркало
    // TerrainFogGroundDistance): всё, что у клиента может осветиться — хоть
    // один угол ближе к грунту, чем предел поиска, — отправляется.
    [Test]
    public void EveryCellTheClientCanLight_IsSent()
    {
        var random = new Random(20261204);
        var cells = new CellType[PaddedSize * PaddedSize];
        for (int index = 0; index < cells.Length; index++)
        {
            cells[index] = random.Next(10) switch
            {
                0 => CellType.Empty,
                1 => CellType.Rock,
                2 => CellType.WhiteSand,
                3 => CellType.BlackRock,
                _ => CellType.RedRock,
            };
        }

        Compute(cells);

        var cache = new PaddedCache(cells);
        float far = TerrainCellFormat.FogFarCells * TerrainCellFormat.FogDistanceScale;
        int lit = 0;
        for (int y = 0; y < ChunkSize; y++)
        {
            for (int x = 0; x < ChunkSize; x++)
            {
                bool canLight = NearestCorner(cache, x, y) < far;
                Assert.That(IsVisible(x, y) || !canLight, Is.True, $"светится, но не отправлено: клетка ({x}, {y})");
                lit += canLight ? 1 : 0;
            }
        }

        Assert.That(lit, Is.GreaterThan(0));
    }

    // Не отправленное — чёрное при любой настройке кромки: все четыре угла за
    // пределом поиска. Запас — клетка на досягаемости по Чебышёву, но
    // наискось, углы дальше предела: отправляется зря, и только в пользу
    // кромки. Карта: штольня вдоль верха чанка (строка 0, столбцы 0–16), ствол
    // вниз от её конца (столбец 16, строки 0–16), грунт в левой кайме (за
    // восемь клеток от чанка) и под чанком.
    [Test]
    public void EveryCellNotSent_IsBeyondTheSearchLimitForAllItsCorners()
    {
        CellType[] cells = Filled(CellType.RedRock);
        for (int x = 8; x <= 24; x++)
        {
            cells[(8 * PaddedSize) + x] = CellType.Empty;
            cells[(46 * PaddedSize) + x] = CellType.Rock;
        }

        for (int y = 8; y <= 24; y++)
        {
            cells[(y * PaddedSize) + 24] = CellType.Empty;
        }

        for (int y = 8; y <= 40; y++)
        {
            cells[(y * PaddedSize) + 0] = CellType.Road;
        }

        Compute(cells);

        var cache = new PaddedCache(cells);
        float far = TerrainCellFormat.FogFarCells * TerrainCellFormat.FogDistanceScale;
        int dark = 0;
        int spare = 0;
        int lit = 0;
        for (int y = 0; y < ChunkSize; y++)
        {
            for (int x = 0; x < ChunkSize; x++)
            {
                bool canLight = NearestCorner(cache, x, y) < far;
                bool visible = IsVisible(x, y);
                Assert.That(visible || !canLight, Is.True, $"светится, но не отправлено: клетка ({x}, {y})");
                dark += !visible ? 1 : 0;
                spare += visible && !canLight ? 1 : 0;
                lit += canLight ? 1 : 0;
            }
        }

        Assert.That(lit, Is.GreaterThan(0));
        Assert.That(dark, Is.GreaterThan(0), "дальше досягаемости — темнота");
        Assert.That(spare, Is.GreaterThan(0), "наискось на досягаемости — запас");
        Assert.That(IsVisible(24, 22), Is.True, "наискось от конца ствола — запас");
        Assert.That(IsVisible(28, 28), Is.False);
        Assert.That(IsVisible(24, 10), Is.True, "восемь клеток от ствола вдоль оси");
        Assert.That(IsVisible(25, 10), Is.False, "девять — темнота");
        Assert.That(IsVisible(0, 22), Is.True, "восемь клеток от грунта в кайме");
    }

    private static float NearestCorner(ICachedCellDataProvider cache, int x, int y)
    {
        float nearest = float.MaxValue;
        for (int cornerY = 0; cornerY < 2; cornerY++)
        {
            for (int cornerX = 0; cornerX < 2; cornerX++)
            {
                nearest = MathF.Min(
                    nearest,
                    TerrainCellMaskCalculator.CalculateFogGroundDistance(
                        cache, PaddedSize, PaddedSize, x + Reach, y + Reach, cornerX, cornerY));
            }
        }

        return nearest;
    }

    private static void Compute(CellType[] padded) =>
        RockFogVisibleCells.Compute(padded, ChunkSize, VisibleRows, GroundDistance, Queue);

    private static CellType[] Filled(CellType type)
    {
        var cells = new CellType[PaddedSize * PaddedSize];
        Array.Fill(cells, type);
        return cells;
    }

    private static int PaddedIndex(int x, int y) => ((y + Reach) * PaddedSize) + x + Reach;

    private static bool IsVisible(int x, int y) => (VisibleRows[y] & (1u << x)) != 0u;

    private static void AssertRows(Func<int, int, bool> expected)
    {
        for (int y = 0; y < ChunkSize; y++)
        {
            for (int x = 0; x < ChunkSize; x++)
            {
                Assert.That(IsVisible(x, y), Is.EqualTo(expected(x, y)), $"клетка ({x}, {y})");
            }
        }
    }

    // Кэш клиента над тем же квадратом: чтение за краем — ошибка, как в
    // настоящем кэше.
    private sealed class PaddedCache(CellType[] cells) : ICachedCellDataProvider
    {
        public int Width => PaddedSize;

        public int Height => PaddedSize;

        public CachedCellInfo GetCell(int x, int y)
        {
            if ((uint)x >= (uint)PaddedSize || (uint)y >= (uint)PaddedSize)
            {
                throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) вне {PaddedSize}x{PaddedSize}");
            }

            return new CachedCellInfo { Type = cells[(y * PaddedSize) + x] };
        }
    }
}
