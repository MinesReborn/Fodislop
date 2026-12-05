#nullable enable

using System;
using UnityEngine;

namespace Kern.World.Streaming;

/// <summary>
/// Круг прогруза — часть мира, которую клиент держит загруженной: все клетки
/// в <see cref="RadiusCells"/> от <see cref="Center"/>. Координаты серверные:
/// начало слева вверху, Y вниз.
///
/// Круг — правило резидентности клиента, а не формат хранения: мир лежит
/// чанками (WorldLayer), и серверная логика — физика, коллизия — работает с
/// чанками как раньше.
/// </summary>
public readonly record struct WorldLoadCircle(Vector2Int Center, int RadiusCells)
{
    public bool Contains(int x, int y)
    {
        long deltaX = x - Center.x;
        long deltaY = y - Center.y;
        return (deltaX * deltaX) + (deltaY * deltaY) <= (long)RadiusCells * RadiusCells;
    }

    /// <summary>
    /// Есть ли в прямоугольнике клеток [minX, minX + sizeX) × [minY, minY + sizeY)
    /// хоть одна клетка круга.
    /// </summary>
    public bool IntersectsRect(int minX, int minY, int sizeX, int sizeY)
    {
        if (sizeX <= 0 || sizeY <= 0)
        {
            return false;
        }

        int nearestX = Math.Clamp(Center.x, minX, minX + sizeX - 1);
        int nearestY = Math.Clamp(Center.y, minY, minY + sizeY - 1);
        return Contains(nearestX, nearestY);
    }

    /// <summary>
    /// Отрезок строки <paramref name="y"/> внутри круга: клетки [minX, maxX].
    /// </summary>
    public bool TryGetRowSpan(int y, out int minX, out int maxX)
    {
        long deltaY = y - Center.y;
        long reachSquared = (long)RadiusCells * RadiusCells - (deltaY * deltaY);
        if (reachSquared < 0)
        {
            minX = 0;
            maxX = -1;
            return false;
        }

        // Наибольшая полуширина, чей квадрат ещё помещается: корень из double
        // может ошибиться на единицу, поэтому границы выверяются умножением.
        int halfWidth = (int)Math.Sqrt((double)reachSquared);
        while (((long)halfWidth * halfWidth) > reachSquared)
        {
            halfWidth--;
        }

        while (((long)(halfWidth + 1) * (halfWidth + 1)) <= reachSquared)
        {
            halfWidth++;
        }

        minX = Center.x - halfWidth;
        maxX = Center.x + halfWidth;
        return true;
    }
}
