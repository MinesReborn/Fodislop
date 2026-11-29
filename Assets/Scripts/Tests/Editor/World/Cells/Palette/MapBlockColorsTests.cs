#nullable enable

namespace Kern.Tests.World;

using System;
using System.Collections.Generic;
using Kern.UI.Map;
using Kern.World;
using MinesServer.Data;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Контракт палитры карты — цветов типов клетки из cells.json: таблица карты
/// старого клиента (OpenMines, <c>MapViewer.InitColorTable</c>) и типы, которых
/// в ней не было, докрашенные рядом с её соседями.
///
/// Ожидаемые значения записаны литералами, а не берутся из
/// <see cref="MapBlockColors"/>: сравнение хелпера с самим собой не является
/// доказательством.
/// </summary>
[TestFixture]
public class MapBlockColorsTests
{
    // Доля сцены, выше которой выработка перестаёт читаться чёрной дырой в породе.
    private const float VoidLuminanceCeiling = 0.02f;

    // Выработка и мёртвая земля: на карте старого клиента они чёрные.
    private static readonly CellType[] s_voidTypes =
    {
        CellType.Empty,
        CellType.BackgroundWithLightTraces,
        CellType.BackgroundWithHeavyTraces,
        CellType.WorldEdge,
        CellType.VolcanoBackground,
    };

    [Test]
    public void EveryNamedCellType_HasAuthoredColor()
    {
        var missing = new List<string>();
        foreach (CellType type in NamedCellTypes())
        {
            if (!MapBlockColors.IsAuthored(type))
            {
                missing.Add($"{type} ({(int)type})");
            }
        }

        Assert.That(
            missing,
            Is.Empty,
            "Каждая порода клетки обязана иметь цвет в палитре карты. " +
            "Добавьте тип в cells.json.");
    }

    [Test]
    public void EveryPaletteEntry_IsReachableFromNamedCellType()
    {
        var named = new HashSet<byte>();
        foreach (CellType type in NamedCellTypes())
        {
            named.Add((byte)type);
        }

        var orphaned = new List<int>();
        for (int index = 0; index < 256; index++)
        {
            if (MapBlockColors.IsAuthored((CellType)index) && !named.Contains((byte)index))
            {
                orphaned.Add(index);
            }
        }

        Assert.That(orphaned, Is.Empty, "В палитре есть цвета для несуществующих типов клеток.");
    }

    [Test]
    public void UnnamedNumericValues_AreNotAuthored_AndReportMissingData()
    {
        var named = new HashSet<byte>();
        foreach (CellType type in NamedCellTypes())
        {
            named.Add((byte)type);
        }

        for (int index = 0; index < 256; index++)
        {
            if (named.Contains((byte)index))
            {
                continue;
            }

            Assert.That(
                MapBlockColors.IsAuthored((CellType)index),
                Is.False,
                $"Значение {index} не является типом клетки и не должно быть помечено как описанное.");
            Assert.That(
                MapBlockColors.GetColor32((CellType)index),
                Is.EqualTo(MapBlockColors.UnknownColor),
                $"Значение {index} должно давать маркер «нет данных», а не произвольный цвет.");
        }
    }

    [TestCase(CellType.WorldEdge, 51, 17, 17)]
    [TestCase(CellType.BuildingRoad, 102, 102, 102)]
    [TestCase(CellType.Gate, 255, 255, 0)]
    [TestCase(CellType.VolcanoBackground, 34, 17, 0)]
    [TestCase(CellType.Empty, 0, 0, 0)]
    [TestCase(CellType.BackgroundWithLightTraces, 15, 11, 3)]
    [TestCase(CellType.BackgroundWithHeavyTraces, 29, 25, 18)]
    [TestCase(CellType.Road, 68, 68, 68)]
    [TestCase(CellType.GoldenRoad, 85, 68, 34)]
    [TestCase(CellType.BuildingDoor, 68, 0, 0)]
    [TestCase(CellType.BuildingCorner, 51, 68, 0)]
    [TestCase(CellType.PolymerRoad, 136, 34, 34)]
    [TestCase(CellType.BlackBoulder1, 255, 97, 107)]
    [TestCase(CellType.BlackBoulder2, 255, 107, 97)]
    [TestCase(CellType.BlackBoulder3, 255, 107, 107)]
    [TestCase(CellType.MetalBoulder1, 255, 187, 251)]
    [TestCase(CellType.MetalBoulder2, 191, 241, 251)]
    [TestCase(CellType.MetalBoulder3, 207, 203, 241)]
    [TestCase(CellType.QuadBlock, 255, 255, 255)]
    [TestCase(CellType.Support, 101, 150, 126)]
    [TestCase(CellType.AliveCyan, 101, 255, 255)]
    [TestCase(CellType.AliveRed, 255, 51, 51)]
    [TestCase(CellType.AliveViol, 255, 101, 255)]
    [TestCase(CellType.AliveBlack, 34, 101, 255)]
    [TestCase(CellType.AliveWhite, 238, 254, 255)]
    [TestCase(CellType.AliveRainbow, 255, 221, 204)]
    [TestCase(CellType.WhiteSand, 204, 204, 204)]
    [TestCase(CellType.DarkWhiteSand, 221, 221, 221)]
    [TestCase(CellType.RustySand, 255, 204, 204)]
    [TestCase(CellType.DarkRustySand, 255, 221, 221)]
    [TestCase(CellType.BlackSand, 170, 170, 170)]
    [TestCase(CellType.DarkBlackSand, 187, 187, 187)]
    [TestCase(CellType.GrayAcid, 184, 153, 51)]
    [TestCase(CellType.PurpleAcid, 184, 136, 187)]
    [TestCase(CellType.Pearl, 119, 68, 68)]
    [TestCase(CellType.DeepLazuriteSand, 34, 68, 153)]
    [TestCase(CellType.DeepMagmaBoulder, 243, 241, 152)]
    [TestCase(CellType.XGreen, 71, 215, 100)]
    [TestCase(CellType.XBlue, 101, 134, 247)]
    [TestCase(CellType.XRed, 247, 82, 67)]
    [TestCase(CellType.XCyan, 132, 238, 247)]
    [TestCase(CellType.XViolet, 255, 135, 231)]
    [TestCase(CellType.DeepObsidianRock, 85, 68, 102)]
    [TestCase(CellType.DeepTurquoiseRock, 68, 170, 187)]
    [TestCase(CellType.DeepRainbowRock, 119, 136, 187)]
    [TestCase(CellType.DeepStripedRock, 102, 119, 136)]
    [TestCase(CellType.MilitaryBlockFrame, 34, 119, 119)]
    [TestCase(CellType.MilitaryBlock, 17, 85, 85)]
    [TestCase(CellType.MilitaryBlockSand, 17, 102, 102)]
    [TestCase(CellType.TeleportBlock, 50, 135, 152)]
    [TestCase(CellType.PassiveAcid, 184, 255, 17)]
    [TestCase(CellType.SuperRainbow, 204, 170, 255)]
    [TestCase(CellType.Skull, 214, 204, 170)]
    [TestCase(CellType.Box, 238, 238, 238)]
    [TestCase(CellType.Lava, 255, 90, 0)]
    [TestCase(CellType.Boulder1, 193, 187, 187)]
    [TestCase(CellType.Boulder2, 187, 193, 187)]
    [TestCase(CellType.Boulder3, 187, 187, 193)]
    [TestCase(CellType.LivingActiveAcid, 184, 255, 34)]
    [TestCase(CellType.CorrosiveActiveAcid, 184, 255, 68)]
    [TestCase(CellType.BlueSand, 112, 160, 183)]
    [TestCase(CellType.DarkBlueSand, 112, 187, 207)]
    [TestCase(CellType.YellowSand, 219, 209, 125)]
    [TestCase(CellType.DarkYellowSand, 181, 168, 57)]
    [TestCase(CellType.GreenBlock, 76, 191, 0)]
    [TestCase(CellType.YellowBlock, 208, 206, 0)]
    [TestCase(CellType.Rock, 133, 81, 166)]
    [TestCase(CellType.FedBlock, 153, 153, 136)]
    [TestCase(CellType.RedBlock, 198, 0, 0)]
    [TestCase(CellType.BuildingWall, 136, 136, 136)]
    [TestCase(CellType.Green, 8, 215, 100)]
    [TestCase(CellType.Red, 255, 0, 0)]
    [TestCase(CellType.Blue, 0, 0, 255)]
    [TestCase(CellType.Violet, 255, 0, 255)]
    [TestCase(CellType.White, 238, 238, 255)]
    [TestCase(CellType.Cyan, 0, 255, 255)]
    [TestCase(CellType.HeavyRock, 211, 159, 166)]
    [TestCase(CellType.BlackRock, 119, 119, 119)]
    [TestCase(CellType.LivingBlackRock, 56, 118, 65)]
    [TestCase(CellType.AliveBlue, 17, 17, 255)]
    [TestCase(CellType.RedRock, 170, 119, 119)]
    [TestCase(CellType.AcidRock, 100, 98, 21)]
    [TestCase(CellType.HypnoRock, 170, 255, 255)]
    [TestCase(CellType.GoldenRock, 227, 191, 120)]
    [TestCase(CellType.DeepRock, 163, 136, 72)]
    [TestCase(CellType.GRock, 51, 153, 120)]
    public void Palette_MatchesTheLegacyMap_ByteExact(CellType type, int r, int g, int b)
    {
        // Регрессия на прежнее хранение в Color: Color(r / 256f) → byte(c * 255f)
        // срезал по единице в каждом ненулевом канале, и палитра темнела.
        Color32 color = MapBlockColors.GetColor32(type);
        Assert.That(color.r, Is.EqualTo((byte)r), $"red of '{type}'");
        Assert.That(color.g, Is.EqualTo((byte)g), $"green of '{type}'");
        Assert.That(color.b, Is.EqualTo((byte)b), $"blue of '{type}'");
        Assert.That(color.a, Is.EqualTo((byte)255), $"alpha of '{type}'");
    }

    [Test]
    public void EveryTerrainType_IsPinnedByThePaletteTest()
    {
        // Литералы выше — весь рельеф: тип, не внесённый в них, мог бы тихо получить любой цвет.
        var pinned = new HashSet<CellType>();
        foreach (TestCaseAttribute attribute in typeof(MapBlockColorsTests)
                     .GetMethod(nameof(Palette_MatchesTheLegacyMap_ByteExact))!
                     .GetCustomAttributes(typeof(TestCaseAttribute), false))
        {
            pinned.Add((CellType)attribute.Arguments[0]);
        }

        var unpinned = new List<string>();
        foreach (CellType type in TerrainCellTypes())
        {
            if (!pinned.Contains(type))
            {
                unpinned.Add($"{type} ({(int)type})");
            }
        }

        Assert.That(unpinned, Is.Empty, "У типа клетки нет литерала в Palette_MatchesTheLegacyMap_ByteExact.");
    }

    [Test]
    public void VoidTypes_AreNearBlack()
    {
        // Выработка на карте старого клиента чёрная: так туннели и провалы читаются в породе.
        var lit = new List<string>();
        foreach (CellType type in s_voidTypes)
        {
            float luminance = Luminance(MapBlockColors.GetColor32(type));
            if (luminance >= VoidLuminanceCeiling)
            {
                lit.Add($"{type} ({luminance:F3})");
            }
        }

        Assert.That(
            lit,
            Is.Empty,
            $"Цвет выработки темнее {VoidLuminanceCeiling:F2} относительной яркости.");
    }

    [Test]
    public void TerrainColors_AreDistinct()
    {
        var firstOwner = new Dictionary<Color32, CellType>();
        var shared = new List<string>();
        foreach (CellType type in TerrainCellTypes())
        {
            Color32 color = MapBlockColors.GetColor32(type);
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
        Assert.That(MapBlockColors.GetColor32(type), Is.EqualTo(MapProjection.UnknownCellSolidColor));
    }

    [Test]
    public void GetPackedColor_MatchesColor32ArgbLayout()
    {
        foreach (CellType type in NamedCellTypes())
        {
            if (!MapBlockColors.IsAuthored(type))
            {
                continue;
            }

            Color32 color = MapBlockColors.GetColor32(type);
            int expected = unchecked((int)(((uint)color.a << 24) |
                ((uint)color.r << 16) |
                ((uint)color.g << 8) |
                color.b));

            Assert.That(MapBlockColors.GetPackedColor(type), Is.EqualTo(expected), $"'{type}'");
        }
    }

    [Test]
    public void GetColor_ProjectsColor32WithoutShiftingChannels()
    {
        // Смысл проверки — ни один канал не смещается. Точность до бита здесь не
        // утверждается: правило округления при касте Color → Color32 задаёт Unity,
        // а не этот проект. Растеризаторы карты байты получают напрямую через
        // GetCellMinimapColor32 и в этот путь не ходят вовсе.
        foreach (CellType type in NamedCellTypes())
        {
            Color32 expected = MapBlockColors.GetColor32(type);
            Color actual = MapBlockColors.GetColor(type);

            Assert.That(actual.r, Is.EqualTo(expected.r / 255f).Within(1f / 512f), $"red of '{type}'");
            Assert.That(actual.g, Is.EqualTo(expected.g / 255f).Within(1f / 512f), $"green of '{type}'");
            Assert.That(actual.b, Is.EqualTo(expected.b / 255f).Within(1f / 512f), $"blue of '{type}'");
            Assert.That(actual.a, Is.EqualTo(expected.a / 255f).Within(1f / 512f), $"alpha of '{type}'");
        }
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
}
