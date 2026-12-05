#nullable enable

using System;
using Kern.World;
using Kern.World.Terrain;
using MinesServer.Data;

namespace Kern.Networking.Dummy;

/// <summary>
/// Какие клетки породы с туманом клиенту нужны, чтобы кромка тумана была
/// целой, — а какие навсегда чёрные, и их можно не отправлять.
/// </summary>
///
/// Туман скалы (TerrainRockFog.hlsl) гасит свет породы с clientFog —
/// красноскала и черноскала — по расстоянию угла клетки до открытого грунта
/// (любой другой тип). Вершина ищет грунт не дальше
/// <see cref="TerrainCellFormat.FogReachCells"/> клеток в каждую сторону, поэтому
/// клетка, у которой ближайший грунт дальше, всегда чёрная — при любой
/// настройке кромки. Такую клиент и не получает: незагруженная клетка для
/// него и есть темнота.
///
/// Отсюда же видно, что открывает копка: выкопанная клетка становится грунтом,
/// и породе с туманом вокруг неё — в пределах той же досягаемости — теперь
/// нужно быть у клиента. Все эти клетки были чёрными (их расстояние до
/// прежнего грунта не меньше досягаемости), поэтому запаздывание раскрытия
/// незаметно.
internal static class RockFogVisibleCells
{
    /// <summary>
    /// Досягаемость поиска вершины, клетки: порода с туманом дальше всегда чёрная.
    /// </summary>
    public const int ReachCells = TerrainCellFormat.FogReachCells;

    private const byte Unreached = byte.MaxValue;

    /// <summary>Сторона квадрата клеток вокруг чанка: чанк и грунт досягаемости с каждой стороны.</summary>
    public static int PaddedSize(int chunkSize) => chunkSize + (ReachCells * 2);

    /// <summary>
    /// Маски строк чанка: бит — клетка, которая должна быть у клиента.
    /// </summary>
    /// <param name="padded">
    /// Квадрат <see cref="PaddedSize"/> на такой же вокруг чанка, по строкам:
    /// грунтом для клеток чанка служит и клетка за его краем.
    /// </param>
    /// <param name="groundDistance">Рабочий буфер на padded.Length: расстояние до грунта.</param>
    /// <param name="queue">Рабочий буфер очереди на padded.Length.</param>
    public static void Compute(
        CellType[] padded,
        int chunkSize,
        uint[] visibleRows,
        byte[] groundDistance,
        int[] queue)
    {
        int paddedSize = PaddedSize(chunkSize);
        int count = padded.Length;
        groundDistance.AsSpan(0, count).Fill(Unreached);

        // Обход в ширину от грунта по восьми соседям: расстояние — Чебышёва,
        // ровно как квадрат поиска вершины.
        int tail = 0;
        for (int index = 0; index < count; index++)
        {
            if (!BlockRegistry.Get(padded[index]).ClientFog)
            {
                groundDistance[index] = 0;
                queue[tail++] = index;
            }
        }

        int head = 0;
        while (head < tail)
        {
            int index = queue[head++];
            int distance = groundDistance[index] + 1;
            if (distance > ReachCells)
            {
                continue;
            }

            int x = index % paddedSize;
            int y = index / paddedSize;
            for (int offsetY = -1; offsetY <= 1; offsetY++)
            {
                int neighbourY = y + offsetY;
                if ((uint)neighbourY >= (uint)paddedSize)
                {
                    continue;
                }

                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (offsetX == 0 && offsetY == 0)
                    {
                        continue;
                    }

                    int neighbourX = x + offsetX;
                    if ((uint)neighbourX >= (uint)paddedSize)
                    {
                        continue;
                    }

                    int neighbour = (neighbourY * paddedSize) + neighbourX;
                    if (groundDistance[neighbour] != Unreached)
                    {
                        continue;
                    }

                    groundDistance[neighbour] = (byte)distance;
                    queue[tail++] = neighbour;
                }
            }
        }

        for (int localY = 0; localY < chunkSize; localY++)
        {
            uint row = 0u;
            int rowStart = ((ReachCells + localY) * paddedSize) + ReachCells;
            for (int localX = 0; localX < chunkSize; localX++)
            {
                if (groundDistance[rowStart + localX] <= ReachCells)
                {
                    row |= 1u << localX;
                }
            }

            visibleRows[localY] = row;
        }
    }
}
