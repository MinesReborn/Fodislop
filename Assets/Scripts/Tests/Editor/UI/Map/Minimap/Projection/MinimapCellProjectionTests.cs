#nullable enable

using Kern.UI;
using NUnit.Framework;
using UnityEngine;

using Kern.UI.Map;

namespace Kern.Tests.UI;

[TestFixture]
public sealed class MinimapCellProjectionTests
{
    [TestCase(160, 80, 79)]
    [TestCase(161, 80, 80)]
    public void PlayerCell_MapsToThePixelSelectedByTheRenderProjection(
        int size,
        int expectedX,
        int expectedY)
    {
        Vector2Int pixel = MinimapCellProjection.ServerCellToPixel(30, 40, 30, 40, size);

        Assert.That(pixel, Is.EqualTo(new Vector2Int(expectedX, expectedY)));
        Assert.That(
            MinimapCellProjection.PixelToServerCell(pixel.x, pixel.y, 30, 40, size),
            Is.EqualTo(new Vector2Int(30, 40)));
    }

    [Test]
    public void IncreasingServerY_MovesTowardLowerTextureRows()
    {
        Vector2Int player = MinimapCellProjection.ServerCellToPixel(30, 40, 30, 40, 160);
        Vector2Int below = MinimapCellProjection.ServerCellToPixel(30, 41, 30, 40, 160);

        Assert.That(below.x, Is.EqualTo(player.x));
        Assert.That(below.y, Is.EqualTo(player.y - 1));
            Assert.That(
                MinimapCellProjection.PixelToServerCell(below.x, below.y, 30, 40, 160),
                Is.EqualTo(new Vector2Int(30, 41)));
    }

    [Test]
    public void ClampToEdge_KeepsInsidePixels_AndPullsOutsideOnesToTheBorder()
    {
        Vector2Int inside = new(80, 40);
        Vector2Int farRight = new(900, 40);
        Vector2Int farUp = new(80, -900);

        Assert.That(MinimapCellProjection.ClampToEdge(ref inside, 160), Is.False, "В поле — как есть.");
        Assert.That(inside, Is.EqualTo(new Vector2Int(80, 40)));

        Assert.That(MinimapCellProjection.ClampToEdge(ref farRight, 160), Is.True);
        Assert.That(farRight, Is.EqualTo(new Vector2Int(158, 40)), "Дальше видимого — в правом краю, знак 3×3 целиком.");

        Assert.That(MinimapCellProjection.ClampToEdge(ref farUp, 160), Is.True);
        Assert.That(farUp, Is.EqualTo(new Vector2Int(80, 1)), "Верх поля — первая строка знака.");
    }

    [Test]
    public void ClampToEdge_OnTheOutermostPixel_MovesOneStepIn()
    {
        // Клетка ещё видна, но знак 3×3 с ней срезался бы: знак сдвигается на пиксель в поле.
        Vector2Int edge = new(0, 159);

        Assert.That(MinimapCellProjection.ClampToEdge(ref edge, 160), Is.True);
        Assert.That(edge, Is.EqualTo(new Vector2Int(1, 158)));
    }
}
