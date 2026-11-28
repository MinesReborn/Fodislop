#nullable enable

namespace Kern.Tests.UI;

using System;
using System.Collections.Generic;
using Kern.UI.Map;
using MinesServer.Data;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Контракт картографической палитры карты.
///
/// Ожидаемые значения записаны литералами, а не берутся из <see cref="MapPalette"/>: сравнение
/// палитры с самой собой не является доказательством.
/// </summary>
[TestFixture]
public sealed class MapPaletteTests
{
    // Доля сцены, ниже которой цвет на карте сливается с туманом неизвестных чанков.
    private const float TerrainLuminanceFloor = 0.10f;

    private static readonly Color32 s_marker = new(1, 2, 3, 4);

    [Test]
    public void EveryNamedCellType_HasColor()
    {
        foreach (CellType type in NamedCellTypes())
        {
            Assert.That(
                MapPalette.Resolve(type, s_marker),
                Is.Not.EqualTo(s_marker),
                $"'{type}' ({(int)type}) обязан иметь цвет в палитре карты.");
        }
    }

    [Test]
    public void UnnamedNumericValues_KeepTheCellColor()
    {
        var named = NamedCellTypeValues();
        for (int index = 0; index < 256; index++)
        {
            if (named.Contains((byte)index))
            {
                continue;
            }

            Assert.That(
                MapPalette.Resolve((CellType)index, s_marker),
                Is.EqualTo(s_marker),
                $"Значение {index} не является типом клетки и не должно получать цвет палитры.");
        }
    }

    [TestCase((CellType)32, 0xB5, 0x98, 0x73)] // Empty
    [TestCase((CellType)117, 0xBC, 0x6A, 0x54)] // RedRock
    [TestCase((CellType)114, 0x5C, 0x64, 0x70)] // BlackRock
    [TestCase((CellType)107, 0x3F, 0xBE, 0x72)] // Green
    [TestCase((CellType)36, 0xE2, 0xB4, 0x52)] // GoldenRoad
    [TestCase((CellType)106, 0xA3, 0xB8, 0xAC)] // BuildingWall
    [TestCase((CellType)91, 0xF0, 0x5A, 0x2A)] // Lava
    [TestCase((CellType)2, 0xA3, 0x52, 0x42)] // WorldEdge
    public void Colors_AreByteExact(CellType type, int r, int g, int b)
    {
        Color32 color = MapPalette.Resolve(type, s_marker);

        Assert.That(color.r, Is.EqualTo((byte)r), $"red of '{type}'");
        Assert.That(color.g, Is.EqualTo((byte)g), $"green of '{type}'");
        Assert.That(color.b, Is.EqualTo((byte)b), $"blue of '{type}'");
        Assert.That(color.a, Is.EqualTo((byte)255), $"alpha of '{type}'");
    }

    [Test]
    public void TerrainColors_StayLight()
    {
        // Средний цвет текстуры клетки темнил карту; палитра обязана оставаться светлой.
        var murky = new List<string>();
        foreach (CellType type in TerrainCellTypes())
        {
            float luminance = Luminance(MapPalette.Resolve(type, s_marker));
            if (luminance < TerrainLuminanceFloor)
            {
                murky.Add($"{type} ({luminance:F3})");
            }
        }

        Assert.That(
            murky,
            Is.Empty,
            $"Цвет типа клетки легче {TerrainLuminanceFloor:F2} относительной яркости.");
    }

    [Test]
    public void TerrainColors_AreDistinct()
    {
        var firstOwner = new Dictionary<Color32, CellType>();
        var shared = new List<string>();
        foreach (CellType type in TerrainCellTypes())
        {
            Color32 color = MapPalette.Resolve(type, s_marker);
            if (firstOwner.TryGetValue(color, out CellType owner))
            {
                shared.Add($"{type} = {owner} ({color.r}, {color.g}, {color.b})");
            }
            else
            {
                firstOwner.Add(color, type);
            }
        }

        Assert.That(shared, Is.Empty, "Два типа клетки не могут делить один цвет карты.");
    }

    [TestCase(CellType.Unloaded)]
    [TestCase(CellType.Pregener)]
    public void NoDataTypes_TakeTheUnknownCellFog(CellType type)
    {
        Assert.That(MapPalette.Resolve(type, s_marker), Is.EqualTo(MapProjection.UnknownCellSolidColor));
    }

    private static CellType[] NamedCellTypes()
    {
        var values = Enum.GetValues(typeof(CellType));
        var types = new CellType[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            types[index] = (CellType)values.GetValue(index)!;
        }

        return types;
    }

    private static HashSet<byte> NamedCellTypeValues()
    {
        var named = new HashSet<byte>();
        foreach (CellType type in NamedCellTypes())
        {
            named.Add((byte)type);
        }

        return named;
    }

    // Unloaded и Pregener — не рельеф: у них нет данных, и они сознательно цвета тумана.
    private static IEnumerable<CellType> TerrainCellTypes()
    {
        foreach (CellType type in NamedCellTypes())
        {
            if (type is not (CellType.Unloaded or CellType.Pregener))
            {
                yield return type;
            }
        }
    }

    private static float Luminance(Color32 color) =>
        (0.2126f * Mathf.GammaToLinearSpace(color.r / 255f)) +
        (0.7152f * Mathf.GammaToLinearSpace(color.g / 255f)) +
        (0.0722f * Mathf.GammaToLinearSpace(color.b / 255f));
}
