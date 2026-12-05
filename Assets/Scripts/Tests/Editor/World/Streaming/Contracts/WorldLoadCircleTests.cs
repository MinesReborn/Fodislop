#nullable enable

using System;
using Kern.Core;
using Kern.World.Streaming;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.World.Streaming;

// Круг прогруза — правило резидентности клиента: все клетки в радиусе от
// центра, серверные координаты. Террейн ждёт и заказывает только его чанки,
// сервер отправляет только его клетки — обе стороны считают круг одинаково.
[TestFixture]
public sealed class WorldLoadCircleTests
{
    private const int Radius = 64;

    private static readonly WorldLoadCircle Circle = new(new Vector2Int(100, 200), Radius);

    [Test]
    public void Contains_IsByCellCenterDistance()
    {
        Assert.That(Circle.Contains(100, 200), Is.True);
        Assert.That(Circle.Contains(100 + Radius, 200), Is.True, "клетка ровно на радиусе — в круге");
        Assert.That(Circle.Contains(100, 200 - Radius), Is.True);
        Assert.That(Circle.Contains(145, 245), Is.True, "45² + 45² = 4050 ≤ 64²");
        Assert.That(Circle.Contains(146, 245), Is.False, "46² + 45² > 64²");
        Assert.That(Circle.Contains(100 + Radius + 1, 200), Is.False);
    }

    // Отрезок строки — ровно те клетки строки, что лежат в круге: ни одной
    // лишней, ни одной пропущенной, на любой высоте.
    [Test]
    public void RowSpan_MatchesContainsCellByCell()
    {
        for (int y = Circle.Center.y - Radius - 2; y <= Circle.Center.y + Radius + 2; y++)
        {
            int expectedFirst = int.MaxValue;
            int expectedLast = int.MinValue;
            for (int x = Circle.Center.x - Radius - 2; x <= Circle.Center.x + Radius + 2; x++)
            {
                if (Circle.Contains(x, y))
                {
                    expectedFirst = Math.Min(expectedFirst, x);
                    expectedLast = Math.Max(expectedLast, x);
                }
            }

            bool hasSpan = Circle.TryGetRowSpan(y, out int first, out int last);
            bool expectedSpan = expectedFirst <= expectedLast;
            Assert.That(hasSpan, Is.EqualTo(expectedSpan), $"строка {y}");
            if (!expectedSpan)
            {
                continue;
            }

            Assert.That(first, Is.EqualTo(expectedFirst), $"строка {y}");
            Assert.That(last, Is.EqualTo(expectedLast), $"строка {y}");
            Assert.That(last - first, Is.EqualTo(2 * (expectedLast - Circle.Center.x)), "отрезок симметричен центру");
        }
    }

    [Test]
    public void RowSpan_OfCenterRow_CoversRadiusBothWays()
    {
        Assert.That(Circle.TryGetRowSpan(200, out int first, out int last), Is.True);
        Assert.That(first, Is.EqualTo(100 - Radius));
        Assert.That(last, Is.EqualTo(100 + Radius));
        Assert.That(Circle.TryGetRowSpan(200 + Radius + 1, out _, out _), Is.False);
    }

    // Прямоугольник задевает круг, когда его ближайшая к центру клетка — в круге.
    [Test]
    public void IntersectsRect_IsDecidedByTheNearestCell()
    {
        Assert.That(Circle.IntersectsRect(96, 192, 32, 32), Is.True, "центр внутри");
        Assert.That(Circle.IntersectsRect(164, 200, 32, 32), Is.True, "ближняя клетка ровно на радиусе");
        Assert.That(Circle.IntersectsRect(165, 200, 32, 32), Is.False);
        Assert.That(Circle.IntersectsRect(96, 136, 32, 32), Is.True, "ближняя клетка (100, 168)");
        Assert.That(Circle.IntersectsRect(10, 10, 0, 5), Is.False, "пустой прямоугольник");
    }

    // Чего требует окно террейна, то сервер уже отправил: между переездами
    // круга игрок стоит не дальше шага от его центра, позиция клиента
    // расходится с серверной на не больше запаса — и любой чанк, который окно
    // ждёт, лежит в отправленном круге. Иначе окно ждало бы чанк, который не
    // приедет никогда.
    [Test]
    public void RequiredChunk_AlwaysLiesInsideTheDeliveredCircle()
    {
        var delivered = new WorldLoadCircle(Vector2Int.zero, WorldLoadPolicy.RadiusCells);
        int step = WorldLoadPolicy.SyncStepCells;
        int skew = WorldLoadPolicy.PositionSkewCells;
        for (int serverX = -step + 1; serverX < step; serverX++)
        {
            for (int serverY = -step + 1; serverY < step; serverY++)
            {
                if ((serverX * serverX) + (serverY * serverY) >= step * step)
                {
                    continue;
                }

                for (int skewX = -skew; skewX <= skew; skewX++)
                {
                    for (int skewY = -skew; skewY <= skew; skewY++)
                    {
                        var required = new WorldLoadCircle(
                            new Vector2Int(serverX + skewX, serverY + skewY),
                            WorldLoadPolicy.RequiredRadiusCells);
                        for (int chunkX = -4; chunkX < 4; chunkX++)
                        {
                            for (int chunkY = -4; chunkY < 4; chunkY++)
                            {
                                if (required.IntersectsRect(chunkX * 32, chunkY * 32, 32, 32))
                                {
                                    Assert.That(
                                        delivered.IntersectsRect(chunkX * 32, chunkY * 32, 32, 32),
                                        Is.True,
                                        $"игрок ({serverX}, {serverY}), клиент ({required.Center.x}, {required.Center.y}): чанк ({chunkX}, {chunkY})");
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    // Самая дальняя клетка экрана на максимальном отдалении камеры должна быть
    // внутри круга, который окно ждёт: иначе на краю экрана была бы темнота.
    //
    // 22 — InteractiveMaximumZoom камеры (CameraZoomController); половина
    // короткой стороны в клетках. Широкий экран обрезается до
    // GameplayCameraDefaults.MaximumVisibleAspect.
    [Test]
    public void RequiredRadius_CoversTheFarthestVisibleCellAtMaximumZoom()
    {
        const float MaximumZoom = 22f;
        float halfWidth = MaximumZoom * GameplayCameraDefaults.MaximumVisibleAspect;
        int farthest = Mathf.CeilToInt(Mathf.Sqrt((halfWidth * halfWidth) + (MaximumZoom * MaximumZoom)));

        Assert.That(WorldLoadPolicy.RequiredRadiusCells, Is.GreaterThanOrEqualTo(farthest));
        Assert.That(WorldLoadPolicy.RadiusCells, Is.EqualTo(64));
    }
}
