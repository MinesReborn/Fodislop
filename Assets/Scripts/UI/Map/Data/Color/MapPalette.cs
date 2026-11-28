#nullable enable

using System.Collections.Generic;
using MinesServer.Data;
using UnityEngine;

namespace Kern.UI.Map;

/// <summary>
/// The colour each cell type is drawn with on every map surface: the minimap, the world map and
/// its mip levels.
/// </summary>
/// <remarks>
/// <see cref="Kern.World.MapBlockColors"/> holds the mean colour of a cell's texture. The art is
/// dark and detailed, so that mean is murky, and at a cell per pixel a map drawn with it is
/// unreadable. The palette is authored per type instead: the hues of the art, lighter and cleaner.
/// Numeric values that are not cell types keep the colour the world reports for them.
/// </remarks>
internal static class MapPalette
{
    // Unloaded and Pregener carry no data: they take the solid tone of the unknown-cell fog.
    private static readonly Dictionary<CellType, Color32> s_entries = new()
    {
        [CellType.Unloaded] = MapProjection.UnknownCellSolidColor,
        [CellType.Pregener] = MapProjection.UnknownCellSolidColor,
        [CellType.WorldEdge] = new Color32(0xA3, 0x52, 0x42, 0xFF),
        [CellType.BuildingRoad] = new Color32(0xC4, 0xB9, 0xA3, 0xFF),
        [CellType.Gate] = new Color32(0xA8, 0x45, 0x45, 0xFF),
        [CellType.VolcanoBackground] = new Color32(0xC0, 0x8A, 0x66, 0xFF),
        [CellType.Empty] = new Color32(0xB5, 0x98, 0x73, 0xFF),
        [CellType.BackgroundWithLightTraces] = new Color32(0xAB, 0x8D, 0x69, 0xFF),
        [CellType.BackgroundWithHeavyTraces] = new Color32(0x98, 0x7A, 0x5C, 0xFF),
        [CellType.Road] = new Color32(0xD8, 0xCF, 0xBC, 0xFF),
        [CellType.GoldenRoad] = new Color32(0xE2, 0xB4, 0x52, 0xFF),
        [CellType.BuildingDoor] = new Color32(0xE4, 0xEC, 0xE6, 0xFF),
        [CellType.BuildingCorner] = new Color32(0x7F, 0x8C, 0xA3, 0xFF),
        [CellType.PolymerRoad] = new Color32(0x74, 0xAE, 0x9F, 0xFF),
        [CellType.BlackBoulder1] = new Color32(0x8E, 0x6E, 0x60, 0xFF),
        [CellType.BlackBoulder2] = new Color32(0x98, 0x7B, 0x62, 0xFF),
        [CellType.BlackBoulder3] = new Color32(0x84, 0x76, 0x5B, 0xFF),
        [CellType.MetalBoulder1] = new Color32(0x91, 0x84, 0xA8, 0xFF),
        [CellType.MetalBoulder2] = new Color32(0x84, 0x99, 0xAC, 0xFF),
        [CellType.MetalBoulder3] = new Color32(0xA5, 0x7F, 0x74, 0xFF),
        [CellType.QuadBlock] = new Color32(0xB8, 0xB8, 0xB6, 0xFF),
        [CellType.Support] = new Color32(0xA9, 0xA2, 0x97, 0xFF),
        [CellType.AliveCyan] = new Color32(0x4E, 0xC6, 0xDC, 0xFF),
        [CellType.AliveRed] = new Color32(0xE8, 0x68, 0x58, 0xFF),
        [CellType.AliveViol] = new Color32(0xAC, 0x70, 0xE0, 0xFF),
        [CellType.AliveBlack] = new Color32(0x6C, 0x68, 0x8E, 0xFF),
        [CellType.AliveWhite] = new Color32(0xB0, 0xB0, 0xE6, 0xFF),
        [CellType.AliveRainbow] = new Color32(0xEE, 0xFE, 0xFF, 0xFF),
        [CellType.WhiteSand] = new Color32(0xE8, 0xDE, 0xC6, 0xFF),
        [CellType.DarkWhiteSand] = new Color32(0xC6, 0xB5, 0x91, 0xFF),
        [CellType.RustySand] = new Color32(0xDB, 0x92, 0x5C, 0xFF),
        [CellType.DarkRustySand] = new Color32(0xB5, 0x65, 0x3C, 0xFF),
        [CellType.BlackSand] = new Color32(0xA5, 0x9E, 0x95, 0xFF),
        [CellType.DarkBlackSand] = new Color32(0x7C, 0x75, 0x6D, 0xFF),
        [CellType.GrayAcid] = new Color32(0xCB, 0xBA, 0xB2, 0xFF),
        [CellType.PurpleAcid] = new Color32(0xAC, 0x4E, 0xCC, 0xFF),
        [CellType.Pearl] = new Color32(0x84, 0xB6, 0xC2, 0xFF),
        [CellType.DeepLazuriteSand] = new Color32(0x58, 0xA6, 0xC8, 0xFF),
        [CellType.DeepMagmaBoulder] = new Color32(0xC6, 0x76, 0x44, 0xFF),
        [CellType.XGreen] = new Color32(0x84, 0xCC, 0x5A, 0xFF),
        [CellType.XBlue] = new Color32(0x8C, 0xA8, 0xEC, 0xFF),
        [CellType.XRed] = new Color32(0xEC, 0x92, 0x70, 0xFF),
        [CellType.XCyan] = new Color32(0x78, 0xC8, 0xD8, 0xFF),
        [CellType.XViolet] = new Color32(0xBC, 0x90, 0xE0, 0xFF),
        [CellType.DeepObsidianRock] = new Color32(0x62, 0x5A, 0x88, 0xFF),
        [CellType.DeepTurquoiseRock] = new Color32(0x68, 0xAE, 0xCA, 0xFF),
        [CellType.DeepRainbowRock] = new Color32(0x8C, 0xA4, 0xDC, 0xFF),
        [CellType.DeepStripedRock] = new Color32(0x84, 0xA4, 0xB4, 0xFF),
        [CellType.MilitaryBlockFrame] = new Color32(0x64, 0x87, 0x9B, 0xFF),
        [CellType.MilitaryBlock] = new Color32(0x74, 0xA3, 0xA8, 0xFF),
        [CellType.MilitaryBlockSand] = new Color32(0x74, 0xB6, 0xE6, 0xFF),
        [CellType.TeleportBlock] = new Color32(0x56, 0xC8, 0xDC, 0xFF),
        [CellType.PassiveAcid] = new Color32(0xCC, 0xA8, 0x3C, 0xFF),
        [CellType.SuperRainbow] = new Color32(0xFF, 0xB4, 0xFF, 0xFF),
        [CellType.Skull] = new Color32(0xDC, 0xD7, 0xC7, 0xFF),
        [CellType.Box] = new Color32(0xC6, 0xAC, 0x7C, 0xFF),
        [CellType.Lava] = new Color32(0xF0, 0x5A, 0x2A, 0xFF),
        [CellType.Boulder1] = new Color32(0x90, 0x90, 0x8E, 0xFF),
        [CellType.Boulder2] = new Color32(0x72, 0x72, 0x70, 0xFF),
        [CellType.Boulder3] = new Color32(0xAA, 0xAA, 0xA8, 0xFF),
        [CellType.LivingActiveAcid] = new Color32(0xB8, 0xFF, 0x22, 0xFF),
        [CellType.CorrosiveActiveAcid] = new Color32(0xB8, 0xFF, 0x44, 0xFF),
        [CellType.BlueSand] = new Color32(0x92, 0xC0, 0xEA, 0xFF),
        [CellType.DarkBlueSand] = new Color32(0x6D, 0x9D, 0xCA, 0xFF),
        [CellType.YellowSand] = new Color32(0xF2, 0xCE, 0x7C, 0xFF),
        [CellType.DarkYellowSand] = new Color32(0xD1, 0xA4, 0x5C, 0xFF),
        [CellType.GreenBlock] = new Color32(0x86, 0xAC, 0x52, 0xFF),
        [CellType.YellowBlock] = new Color32(0xD6, 0xA0, 0x44, 0xFF),
        [CellType.Rock] = new Color32(0x7A, 0x83, 0xC6, 0xFF),
        [CellType.FedBlock] = new Color32(0xD2, 0xD2, 0xBF, 0xFF),
        [CellType.RedBlock] = new Color32(0xCC, 0x58, 0x46, 0xFF),
        [CellType.BuildingWall] = new Color32(0xA3, 0xB8, 0xAC, 0xFF),
        [CellType.Green] = new Color32(0x3F, 0xBE, 0x72, 0xFF),
        [CellType.Red] = new Color32(0xE2, 0x56, 0x4A, 0xFF),
        [CellType.Blue] = new Color32(0x4A, 0x80, 0xE0, 0xFF),
        [CellType.Violet] = new Color32(0x9E, 0x64, 0xD8, 0xFF),
        [CellType.White] = new Color32(0xEC, 0xE9, 0xF3, 0xFF),
        [CellType.Cyan] = new Color32(0x38, 0xBD, 0xD4, 0xFF),
        [CellType.HeavyRock] = new Color32(0xB5, 0x80, 0x5E, 0xFF),
        [CellType.BlackRock] = new Color32(0x5C, 0x64, 0x70, 0xFF),
        [CellType.LivingBlackRock] = new Color32(0x58, 0x70, 0x6A, 0xFF),
        [CellType.AliveBlue] = new Color32(0x5A, 0x8A, 0xE0, 0xFF),
        [CellType.RedRock] = new Color32(0xBC, 0x6A, 0x54, 0xFF),
        [CellType.AcidRock] = new Color32(0xC0, 0xB0, 0x42, 0xFF),
        [CellType.HypnoRock] = new Color32(0xA8, 0xF4, 0xF0, 0xFF),
        [CellType.GoldenRock] = new Color32(0xE6, 0xB8, 0x46, 0xFF),
        [CellType.DeepRock] = new Color32(0x94, 0xB2, 0x52, 0xFF),
        [CellType.GRock] = new Color32(0xBC, 0x96, 0x44, 0xFF),
    };

    /// <summary>
    /// The palette colour of <paramref name="type"/>, or <paramref name="cellColor"/> when the
    /// palette does not describe it.
    /// </summary>
    public static Color32 Resolve(CellType type, Color32 cellColor) =>
        s_entries.TryGetValue(type, out Color32 color) ? color : cellColor;
}
