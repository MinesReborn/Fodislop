#nullable enable

namespace Kern.World.Terrain;

// Зеркало Assets/Shaders/Terrain/Cells/Format/TerrainCellFormat.hlsl — только данные.
// Источник правды — шейдер: имя здесь — имя оттуда без KERN_TERRAIN_ в
// PascalCase, значение то же. TerrainCellFormatMirrorTests читает HLSL и
// роняет сборку, если хоть одна константа разошлась или пропала.
public static class TerrainCellFormat
{
    // Клетка.
    public const uint CellBits = 8u;
    public const uint CellsPerWord = 4u;

    // Строка типа.
    public const float CellTexels = 32f;
    public const uint TypePixelMask = 0xFFFu;
    public const int TypePixelHighShift = 12;
    public const int TypeByteShift = 24;

    public const uint TypeSlotMask = 7u;
    public const uint TypeBackground = 1u << 3;
    public const uint TypeOpaqueOwn = 1u << 4;
    public const uint TypeOpaqueAny = 1u << 5;
    public const int TypeTextureAnchorShift = 6;
    public const int TypeOutlineShift = 7;
    public const uint TypeFog = 1u << 10;
    public const int TypeFogKeepShift = 11;
    public const uint TypeFogKeepMask = 3u;
    public const uint TypeAnimationTypeMask = 0xFu;
    public const int TypeAnimationTypeShift = 19;
    public const int TypeAnimationPaletteShift = 14;
    public const uint TypeAnimationPaletteMask = 7u;
    public const int TypeDecalTextureIndexShift = 23;
    public const uint TypeDecalTextureIndexMask = 0xFFu;

    public const int TypeGlowShift = 16;

    public const uint DecalPlacementPercent = 20u;

    // Код декали клетки.
    public const uint DecalVariants = 16u;
    public const int DecalRotationShift = 4;
    public const int DecalMirrorShift = 6;
    public const int DecalOffsetXShift = 7;
    public const int DecalOffsetYShift = 9;

    // Маска открытого грунта: блок строк × столбцов окна клеток (кольцо без
    // шва: столбец и строка 0 — кайма слева и снизу от начала меша), бит —
    // клетка без clientFog.
    public const int OpenBlockRows = 8;
    public const int OpenBlockColumns = 16;

    // Туман скалы: слово animData.w (FogData) — расстояние угла квада до грунта
    // в 1/16 клетки (младшие семь бит), доля цвета клетки под сплошным туманом,
    // непрозрачность атласа, признак тумана. Кромка тумана широкая, поэтому
    // вершина ищет грунт дальше её сплошной части.
    public const int FogReachCells = 8;
    public const float FogFarCells = 7.75f;
    public const int FogMaxBlockReads = 6;
    public const float FogDistanceScale = 16f;
    public const int FogKeepShift = 7;
    public const uint FogKeepMask = 3u;
    public const float FogKeepScale = 0.25f;
    public const uint FogOpaque = 1u << 9;
    public const uint FogOwn = 1u << 10;

    // Флаги света.
    public const float GlowFractionScale = 0.25f;
}
