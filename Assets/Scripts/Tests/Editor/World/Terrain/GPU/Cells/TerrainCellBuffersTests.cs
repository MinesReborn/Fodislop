#nullable enable

using System;
using Kern.World.Terrain;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.World;

// Маска открытого грунта лежит по окну, прямоугольники грязных клеток — по
// кольцу. Окно начинается за клетку до начала меша: для меша с началом (300, 500)
// столбец 0 окна — слот 35 кольца 66, строка 0 — слот 49 кольца 50. Грунт для
// маски — клетка без clientFog.
[TestFixture]
public sealed class TerrainCellBuffersTests
{
    private const int MeshWidth = 64;
    private const int MeshHeight = 48;
    private const int RingWidth = 66;
    private const int RingHeight = 50;
    private const int BlockColumns = 5;
    private const int BlockRows = 7;
    private const int OriginX = 300;
    private const int OriginY = 500;

    private static (bool Found, int First, int Count) Range(int ringX, int ringY, int width, int height)
    {
        bool found = TerrainCellBuffers.TryOpenBlockRange(
            ringX, ringY, width, height, OriginX, OriginY, RingWidth, RingHeight, BlockColumns, out int first, out int count);
        return (found, first, count);
    }

    [Test]
    public void RectInsideTheWindowCoversItsBlocks()
    {
        // Слоты 36-45 — столбцы 1-10 (блок 0), строки кольца 0-3 — строки 1-4 (блок 0).
        Assert.That(Range(36, 0, 10, 4), Is.EqualTo((true, 0, 1)));
    }

    [Test]
    public void RectAcrossBlockEdgesCoversTheStaircaseOfBlocks()
    {
        // Столбцы 31-42 — блоки 1-2, строки 11-19 — блоки 1-2.
        Assert.That(Range(0, 10, 12, 9), Is.EqualTo((true, 6, 7)));
    }

    [Test]
    public void RingSeamInsideTheWindowIsNotASplit()
    {
        // Слоты 63, 64, 65, 0, 1 — столбцы 28-32 подряд (блоки 1-2): шов кольца
        // внутри окна; строки кольца 3-4 — строки 4-5.
        Assert.That(Range(63, 3, 5, 2), Is.EqualTo((true, 1, 2)));
    }

    [Test]
    public void RectAcrossTheWindowStartSplits()
    {
        // Слоты 34, 35, 36 — столбцы 65, 0, 1; строки кольца 48, 49, 0 — строки 49, 0, 1.
        Assert.That(Range(34, 3, 3, 1).Found, Is.False);
        Assert.That(Range(30, 48, 4, 3).Found, Is.False);
    }

    // Сдвиг окна: в кольце приезжает только новая колонна, а маска лежит по
    // окну — вся она переезжает. С прежней раскладкой шейдер искал грунт в
    // сдвинутых клетках, и туман после первого шага камеры пропадал.
    [Test]
    public void ScrolledWindowRelaysTheWholeMask()
    {
        // Колонна грунта — столбец 22 окна, блок 1; новая колонна кольца — столбец 65, блок 4.
        var ground = GroundColumn(OriginX - 1 + 22);
        using var buffers = new TerrainCellBuffers();
        buffers.EnsureCapacity(MeshWidth, MeshHeight);

        FillWindow(buffers, OriginX, ground);
        buffers.MarkAllDirty();
        buffers.Apply(OriginX, OriginY);
        AssertMask(buffers, OriginX, OriginY, ground);

        // Шаг без клеток: окно уходит на клетку, маска следует за ним.
        buffers.Apply(OriginX + 1, OriginY);
        AssertMask(buffers, OriginX + 1, OriginY, ground);

        // Сдвиг с полосой новых клеток: уезжает она, маска — всё равно целиком.
        FillWindow(buffers, OriginX + 2, ground);
        buffers.MarkCells(OriginX + 2 + MeshWidth - 1, OriginY, 1, MeshHeight);
        buffers.Apply(OriginX + 2, OriginY);
        AssertMask(buffers, OriginX + 2, OriginY, ground);
    }

    // Клетка меняется без сдвига окна (выкопали колонну блоков): маска
    // обновляется блоками задетой полосы, остальное остаётся на месте.
    [Test]
    public void PatchedColumnUpdatesItsBlocksWithoutMovingTheRest()
    {
        var ground = GroundColumn(OriginX - 1 + 22);
        using var buffers = new TerrainCellBuffers();
        buffers.EnsureCapacity(MeshWidth, MeshHeight);

        FillWindow(buffers, OriginX, ground);
        buffers.MarkAllDirty();
        buffers.Apply(OriginX, OriginY);
        AssertMask(buffers, OriginX, OriginY, ground);

        // Новая колонна грунта — столбец 40 окна, только строки меша 1-48.
        int dugX = OriginX + 39;
        for (int row = 0; row < MeshHeight; row++)
        {
            buffers.SetCell(dugX, OriginY + row, TerrainCellData.PackCell(CellType.Empty));
        }

        buffers.MarkCells(dugX, OriginY, 1, MeshHeight);
        buffers.Apply(OriginX, OriginY);
        AssertMask(
            buffers,
            OriginX,
            OriginY,
            (x, y) => ground(x, y) || (x == dugX && y >= OriginY && y < OriginY + MeshHeight));
    }

    // Порода без тумана — открытый грунт маски: туман считается только по
    // красноскалу и черноскалу, его кромка отстоит и от другой породы.
    [Test]
    public void RockWithoutFogIsOpenGroundOfTheMask()
    {
        const int OreX = OriginX + 20;
        const int OreY = OriginY + 10;
        using var buffers = new TerrainCellBuffers();
        buffers.EnsureCapacity(MeshWidth, MeshHeight);

        FillWindow(buffers, OriginX, (_, _) => false);
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                buffers.SetCell(OreX + column, OreY + row, TerrainCellData.PackCell(CellType.Rock));
            }
        }

        buffers.MarkCells(OreX, OreY, 3, 3);
        buffers.Apply(OriginX, OriginY);
        AssertMask(
            buffers,
            OriginX,
            OriginY,
            (x, y) => x >= OreX && x < OreX + 3 && y >= OreY && y < OreY + 3);
    }

    // Кольцо клеток вокруг начала меша: порода с туманом везде, грунт — где велит ground.
    private static void FillWindow(TerrainCellBuffers buffers, int originX, Func<int, int, bool> ground)
    {
        for (int row = -1; row <= MeshHeight; row++)
        {
            for (int column = -1; column <= MeshWidth; column++)
            {
                int worldX = originX + column;
                int worldY = OriginY + row;
                buffers.SetCell(
                    worldX,
                    worldY,
                    TerrainCellData.PackCell(ground(worldX, worldY) ? CellType.Empty : CellType.RedRock));
            }
        }
    }

    private static Func<int, int, bool> GroundColumn(int groundX) => (x, _) => x == groundX;

    // Блок маски по числам: бит — клетка окна стоит на грунте.
    private static TerrainOpenBlock ExpectedBlock(
        int originX,
        int originY,
        Func<int, int, bool> ground,
        int blockColumn,
        int blockRow)
    {
        Span<uint> lanes = stackalloc uint[4];
        for (int row = 0; row < TerrainCellFormat.OpenBlockRows; row++)
        {
            for (int column = 0; column < TerrainCellFormat.OpenBlockColumns; column++)
            {
                int windowColumn = (blockColumn * TerrainCellFormat.OpenBlockColumns) + column;
                int windowRow = (blockRow * TerrainCellFormat.OpenBlockRows) + row;
                if (windowColumn < RingWidth && windowRow < RingHeight &&
                    ground(originX - 1 + windowColumn, originY - 1 + windowRow))
                {
                    lanes[row >> 1] |= 1u << (column + ((row & 1) * 16));
                }
            }
        }

        return new TerrainOpenBlock(lanes[0], lanes[1], lanes[2], lanes[3]);
    }

    private static void AssertMask(TerrainCellBuffers buffers, int originX, int originY, Func<int, int, bool> ground)
    {
        for (int blockRow = 0; blockRow < BlockRows; blockRow++)
        {
            for (int blockColumn = 0; blockColumn < BlockColumns; blockColumn++)
            {
                Assert.That(
                    buffers.GetOpenBlock((blockRow * BlockColumns) + blockColumn),
                    Is.EqualTo(ExpectedBlock(originX, originY, ground, blockColumn, blockRow)),
                    $"блок ({blockColumn}, {blockRow}) окна от ({originX}, {originY})");
            }
        }
    }
}
