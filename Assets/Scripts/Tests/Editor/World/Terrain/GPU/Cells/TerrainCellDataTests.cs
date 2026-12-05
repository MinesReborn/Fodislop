#nullable enable

using System.Runtime.InteropServices;
using Kern.World;
using Kern.World.Terrain;
using MinesServer.Data;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.World;

// Раскладка TerrainCellData против чисел, посчитанных вручную по таблице
// битов в TerrainCellFormat.hlsl.
[TestFixture]
public sealed class TerrainCellDataTests
{
    [Test]
    public void CellIsOneByteAndTypeIsFourUints()
    {
        Assert.That(Marshal.SizeOf<TerrainCell>(), Is.EqualTo(1));
        Assert.That(Marshal.SizeOf<TerrainTypeRow>(), Is.EqualTo(16));
    }

    [Test]
    public void ZeroTypeMeansNoCell()
    {
        // Шейдер отличает пустой слот по нулевому типу без отдельного бита.
        Assert.That((int)CellType.Unloaded, Is.Zero);
    }

    [Test]
    public void CellIsItsType()
    {
        TerrainCell cell = TerrainCellData.PackCell((CellType)0x5A);

        Assert.That(cell.Bits, Is.EqualTo((byte)0x5A));
        Assert.That(TerrainCellData.TypeOf(cell), Is.EqualTo((CellType)0x5A));
    }

    // Константы искажения целые и меньше 2^24: во float шейдера они точные.
    [Test]
    public void DistortionConstantsAreExactInFloat()
    {
        Vector4[] vectors = TerrainCellData.PackDistortion();
        Assert.That(vectors, Has.Length.EqualTo(TerrainCellData.DistortionVectorCount));
        foreach (Vector4 vector in vectors)
        {
            foreach (float value in new[] { vector.x, vector.y, vector.z, vector.w })
            {
                Assert.That(value % 1f, Is.Zero);
                Assert.That(Mathf.Abs(value), Is.LessThan(1 << 24));
            }
        }
    }

    [Test]
    public void TypeFieldsLandOnTheirBits()
    {
        TerrainTypeRow row = TerrainCellData.PackType(new TerrainTypeFields(
            Type: CellType.Rock,
            Block: new BlockDefinition(
                Passable: false,
                MovementCooldownMs: 100,
                DrawLayer: CellDrawLayer.Foreground,
                Outline: CellOutline.Corner,
                TextureName: "",
                TextureAnchor: CellTextureAnchor.World,
                TileGroup: null,
                DecalTextureName: null,
                ReliefGroup: 4,
                AnimationType: CellAnimationType.Faceted,
                AnimationPalette: 0,
                FrameAnimationSpeed: 1.5f,
                Emission: true,
                MapColor: default),
            Slot: 2,
            AtlasRect: new Vector4(0.25f, 0.5f, 0.125f, 1f),
            TileSize: 0.03125f,
            FrameCount: 3,
            FrameHeightTiles: 2f,
            OpaqueOwn: true,
            OpaqueAny: true,
            HasTileGroup: true,
            TileGroupId: 3,
            DecalTextureIndex: 2));

        // Тайл 1/32 — атлас 1024: x 256, y 512 << 12, кадров 3 << 24;
        // w 128, h 1024 << 12, кайма 4 << 24.
        Assert.That(row.AtlasXY, Is.EqualTo(0x03200100u));
        Assert.That(row.AtlasWH, Is.EqualTo(0x04400080u));
        // слот 2, блок (бит пола 0), непрозрачен 10 и 20, по миру 40, угол 5 << 7,
        // тип Faceted 5 << 19, decal ID 2 << 23.
        Assert.That(row.Look, Is.EqualTo(0x012802F2u));
        // скорость 1.5 в half — 3E00, свечение 255 << 16, тайлгруппа (3 + 1) << 24.
        Assert.That(row.SpeedGlowTile, Is.EqualTo(0x04FF3E00u));
    }

    [Test]
    public void PaletteAndNoTextureLandOnTheirBits()
    {
        var type = (CellType)0x5A;
        TerrainTypeRow row = TerrainCellData.PackType(new TerrainTypeFields(
            Type: type,
            Block: new BlockDefinition(
                Passable: false,
                MovementCooldownMs: 100,
                DrawLayer: CellDrawLayer.Background,
                Outline: CellOutline.Wall,
                TextureName: "",
                TextureAnchor: CellTextureAnchor.Cell,
                TileGroup: null,
                DecalTextureName: null,
                ReliefGroup: 0,
                AnimationType: CellAnimationType.Prismatic,
                AnimationPalette: 5,
                FrameAnimationSpeed: 50f,
                Emission: false,
                MapColor: default),
            Slot: 0,
            AtlasRect: Vector4.zero,
            TileSize: 0f,
            FrameCount: 1,
            FrameHeightTiles: 1f,
            OpaqueOwn: false,
            OpaqueAny: false,
            HasTileGroup: false,
            TileGroupId: 7));

        // кадров 1 << 24; прямоугольника нет.
        Assert.That(row.AtlasXY, Is.EqualTo(0x01000000u));
        Assert.That(row.AtlasWH, Is.Zero);
        // проходим 8, стена 4 << 7, палитра 5 << 14, тип Prismatic 6 << 19.
        Assert.That(row.Look, Is.EqualTo(0x00314208u));
        // скорость 50 в half — 5240, свечения нет; номер тайлгруппы без
        // самой группы не пишется.
        Assert.That(row.SpeedGlowTile, Is.EqualTo(0x5240u));
    }

    // Клиентская анимация занимает поле только при серверной None; заданная
    // сервером остаётся на месте. Присланная сервером CrustLife идёт тем же кодом.
    [Test]
    public void ClientAnimationTakesTheFieldOnlyWithoutAServerOne()
    {
        Assert.That(
            TerrainCellData.AnimationCode(WithAnimations(CellAnimationType.None, CellAnimationType.CrustLife)),
            Is.EqualTo((uint)CellAnimationType.CrustLife));
        Assert.That(
            TerrainCellData.AnimationCode(WithAnimations(CellAnimationType.Molten, CellAnimationType.CrustLife)),
            Is.EqualTo((uint)CellAnimationType.Molten));
        Assert.That(
            TerrainCellData.AnimationCode(WithAnimations(CellAnimationType.CrustLife, CellAnimationType.None)),
            Is.EqualTo((uint)CellAnimationType.CrustLife));
        Assert.That(
            TerrainCellData.AnimationCode(WithAnimations(CellAnimationType.None, CellAnimationType.None)),
            Is.Zero);
    }

    [Test]
    public void TileDescriptorsArePackedFourPerWord()
    {
        uint[] words = TerrainCellData.PackTileDescriptors();
        Assert.That(words, Has.Length.EqualTo(64));
        for (int mask = 0; mask < 256; mask++)
        {
            Assert.That(
                (words[mask >> 2] >> ((mask & 3) * 8)) & 0xFFu,
                Is.EqualTo(TileBitmaskConverter.GetDescriptor((byte)mask)),
                $"маска {mask}");
        }
    }

    [Test]
    public void DecalPlacementIsDeterministicForTextureIndex()
    {
        Assert.That(TerrainDecalCatalog.Place(2, 3, 0), Is.EqualTo(639));
        Assert.That(TerrainDecalCatalog.Place(0, 3, 0), Is.Zero);
    }

    // Флаг тумана — бит 10 строки типа, видимость клетки под ним — биты 11-12:
    // без clientFog они свободны, остальные поля слова look туман не трогает.
    [Test]
    public void ClientFogLandsOnItsBit()
    {
        TerrainTypeRow fog = TerrainCellData.PackType(FogFields(clientFog: true));
        TerrainTypeRow clear = TerrainCellData.PackType(FogFields(clientFog: false));

        Assert.That(fog.Look & TerrainCellFormat.TypeFog, Is.EqualTo(TerrainCellFormat.TypeFog));
        Assert.That(clear.Look & TerrainCellFormat.TypeFog, Is.Zero);
        Assert.That(FogKeep(fog), Is.Zero);
        Assert.That(fog.Look & ~FogBits, Is.EqualTo(clear.Look & ~FogBits));
    }

    // Видимость клетки под туманом — четверти в битах 11-12: 0.25 — 1, 0.5 — 2,
    // 0.75 — 3. Без самого тумана поле не пишется.
    [TestCase(0.25f, 1u)]
    [TestCase(0.5f, 2u)]
    [TestCase(0.75f, 3u)]
    public void FogVisibilityLandsOnItsBits(float visibility, uint expected)
    {
        TerrainTypeRow fog = TerrainCellData.PackType(FogFields(clientFog: true, visibility));
        TerrainTypeRow noFog = TerrainCellData.PackType(FogFields(clientFog: false, visibility));

        Assert.That(FogKeep(fog), Is.EqualTo(expected));
        Assert.That(fog.Look & ~FogBits, Is.EqualTo(TerrainCellData.PackType(FogFields(clientFog: false)).Look));
        Assert.That(noFog.Look & FogBits, Is.Zero);
    }

    // Открытый грунт тумана — всякая загруженная клетка без clientFog:
    // выкопанный грунт, дороги, ворота, порода, песок, двери. Порода с туманом
    // — красноскал и черноскал — кромку тумана не открывает. Незагруженная
    // клетка — не грунт: темнота и есть непрогруженное, грунтом она рвала бы
    // кромку у края прогруза.
    [TestCase(CellType.Empty, true)]
    [TestCase(CellType.Road, true)]
    [TestCase(CellType.Gate, true)]
    [TestCase(CellType.BuildingRoad, true)]
    [TestCase(CellType.Rock, true)]
    [TestCase(CellType.WhiteSand, true)]
    [TestCase(CellType.BuildingDoor, true)]
    [TestCase(CellType.Unloaded, false)]
    [TestCase(CellType.RedRock, false)]
    [TestCase(CellType.BlackRock, false)]
    public void OpenGroundIsEveryLoadedCellWithoutFog(CellType type, bool expected)
    {
        Assert.That(TerrainCellData.IsOpenGround(type), Is.EqualTo(expected));
        Assert.That(TerrainCellData.IsOpenGround(TerrainCellData.PackCell(type)), Is.EqualTo(expected));
    }

    // Блок маски открытого грунта — 8 строк × 16 столбцов окна: компонент —
    // пара строк, в каждой младшие 16 бит — чётная строка, старшие — нечётная,
    // бит — столбец в блоке. Клетки за краем окна в блок не входят. Окно
    // разворачивает кольцо от начала меша: столбец 0 окна — originX - 1 в мире.
    [Test]
    public void OpenBlockPacksOpenCellsOfItsRowsAndColumns()
    {
        const int RingWidth = 20;
        const int RingHeight = 10;
        const int OriginX = 43;
        const int OriginY = -7;
        var ring = new TerrainCell[RingWidth * RingHeight];
        for (int index = 0; index < ring.Length; index++)
        {
            ring[index] = TerrainCellData.PackCell(CellType.RedRock);
        }

        // Открытый грунт в клетку окна (столбец, строка): мировая координата по модулю размера кольца.
        void Open(int column, int row, CellType type)
        {
            int worldX = ((OriginX - 1 + column) % RingWidth + RingWidth) % RingWidth;
            int worldY = ((OriginY - 1 + row) % RingHeight + RingHeight) % RingHeight;
            ring[(worldY * RingWidth) + worldX] = TerrainCellData.PackCell(type);
        }

        Open(0, 0, CellType.Empty);
        Open(15, 0, CellType.Road);
        Open(2, 1, CellType.BlackRock);
        Open(16, 1, CellType.Empty);
        Open(19, 1, CellType.Gate);
        Open(5, 4, CellType.Rock);
        Open(9, 2, CellType.Unloaded);
        Open(3, 6, CellType.WhiteSand);
        Open(16, 8, CellType.Empty);
        Open(19, 9, CellType.Road);

        TerrainOpenBlock first = TerrainCellData.PackOpenBlock(ring, RingWidth, RingHeight, OriginX, OriginY, 0, 0);
        Assert.That(first.Rows01, Is.EqualTo(1u | (1u << 15)), "строки 0 и 1, столбцы 0-15");
        Assert.That(first.Rows01 >> 16, Is.Zero, "черноскал — не грунт");
        Assert.That(first.Rows23, Is.Zero, "незагруженная клетка — не грунт");
        Assert.That(first.Rows45, Is.EqualTo(1u << 5), "порода без тумана — грунт");
        Assert.That(first.Rows67, Is.EqualTo(1u << 3), "песок — грунт");

        TerrainOpenBlock secondColumn = TerrainCellData.PackOpenBlock(ring, RingWidth, RingHeight, OriginX, OriginY, 1, 0);
        Assert.That(secondColumn.Rows01, Is.EqualTo(((1u << 0) | (1u << 3)) << 16), "строка 1, столбцы 16-19");
        Assert.That(secondColumn.Rows23, Is.Zero);
        Assert.That(secondColumn.Rows45, Is.Zero);
        Assert.That(secondColumn.Rows67, Is.Zero);

        TerrainOpenBlock last = TerrainCellData.PackOpenBlock(ring, RingWidth, RingHeight, OriginX, OriginY, 1, 1);
        Assert.That(last.Rows01, Is.EqualTo(1u | ((1u << 3) << 16)), "строки 8 и 9");
        Assert.That(last.Rows23, Is.Zero);
        Assert.That(last.Rows45, Is.Zero);
        Assert.That(last.Rows67, Is.Zero, "строк 10-15 в кольце нет");

        Assert.That(
            TerrainCellData.PackOpenBlock(ring, RingWidth, RingHeight, OriginX, OriginY, 0, 1),
            Is.EqualTo(new TerrainOpenBlock(0u, 0u, 0u, 0u)));
    }

    private const uint FogBits =
        TerrainCellFormat.TypeFog | (TerrainCellFormat.TypeFogKeepMask << TerrainCellFormat.TypeFogKeepShift);

    private static uint FogKeep(TerrainTypeRow row) =>
        (row.Look >> TerrainCellFormat.TypeFogKeepShift) & TerrainCellFormat.TypeFogKeepMask;

    private static BlockDefinition WithAnimations(
        CellAnimationType animation,
        CellAnimationType clientAnimation) => new(
        Passable: false,
        MovementCooldownMs: 100,
        DrawLayer: CellDrawLayer.Foreground,
        Outline: CellOutline.Wavy,
        TextureName: "",
        TextureAnchor: CellTextureAnchor.World,
        TileGroup: null,
        DecalTextureName: null,
        ReliefGroup: 5,
        AnimationType: animation,
        AnimationPalette: 0,
        FrameAnimationSpeed: 6f,
        Emission: false,
        MapColor: default,
        ClientAnimationType: clientAnimation);
    private static TerrainTypeFields FogFields(bool clientFog, float visibility = 0f) => new(
        Type: CellType.BlackRock,
        Block: new BlockDefinition(
            Passable: false,
            MovementCooldownMs: 100,
            DrawLayer: CellDrawLayer.Foreground,
            Outline: CellOutline.Wavy,
            TextureName: "",
            TextureAnchor: CellTextureAnchor.World,
            TileGroup: null,
            DecalTextureName: null,
            ReliefGroup: 5,
            AnimationType: CellAnimationType.None,
            AnimationPalette: 0,
            FrameAnimationSpeed: 6f,
            Emission: false,
            MapColor: default,
            ClientFog: clientFog,
            ClientFogVisibility: visibility),
        Slot: 0,
        AtlasRect: Vector4.zero,
        TileSize: 0f,
        FrameCount: 1,
        FrameHeightTiles: 1f,
        OpaqueOwn: false,
        OpaqueAny: false,
        HasTileGroup: false,
        TileGroupId: 0);
}
