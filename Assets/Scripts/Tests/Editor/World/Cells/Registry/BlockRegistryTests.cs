#nullable enable

using System.IO;
using Kern.World;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets.Connection;
using NUnit.Framework;

namespace Kern.Tests.World;

// cells.json — источник каждого поля типа: значения ниже записаны там явно.
[TestFixture]
public sealed class BlockRegistryTests
{
    // Подложка — тип с drawLayer: Underlay, ровно один.
    [Test]
    public void UnderlayIsTheOneMarkedType()
    {
        Assert.That(BlockRegistry.UnderlayType, Is.EqualTo(CellType.Empty));
    }

    // Что под клеткой, не задаётся: фон лежит сам на себе, передний план —
    // на подложке.
    [TestCase(CellType.Empty, CellType.Empty)]
    [TestCase(CellType.Road, CellType.Road)]
    [TestCase(CellType.Gate, CellType.Gate)]
    [TestCase(CellType.VolcanoBackground, CellType.VolcanoBackground)]
    [TestCase(CellType.BuildingDoor, CellType.Empty)]
    [TestCase(CellType.BuildingWall, CellType.Empty)]
    [TestCase(CellType.Rock, CellType.Empty)]
    [TestCase(CellType.Unloaded, CellType.Empty)]
    public void UnderFollowsShape(CellType type, CellType expected)
    {
        Assert.That(Kern.World.Terrain.TerrainCellData.UnderOf(type), Is.EqualTo(expected));
    }

    [TestCase(CellType.WhiteSand, CellOutline.Round)]
    [TestCase(CellType.Lava, CellOutline.Round)]
    [TestCase(CellType.Empty, CellOutline.Rigid)]
    [TestCase(CellType.Rock, CellOutline.Wavy)]
    [TestCase(CellType.Boulder1, CellOutline.Rigid)]
    [TestCase(CellType.BuildingWall, CellOutline.Wall)]
    [TestCase(CellType.BuildingCorner, CellOutline.Corner)]
    [TestCase(CellType.BuildingDoor, CellOutline.Door)]
    public void OutlineIsAuthored(CellType type, CellOutline outline)
    {
        Assert.That(BlockRegistry.Get(type).Outline, Is.EqualTo(outline));
    }

    [Test]
    public void LavaIsMoltenAtItsOwnSpeedAndGlows()
    {
        BlockDefinition lava = BlockRegistry.Get(CellType.Lava);
        Assert.That(lava.AnimationType, Is.EqualTo(CellAnimationType.Molten));
        Assert.That(lava.FrameAnimationSpeed, Is.EqualTo(10f));
        Assert.That(lava.Emission, Is.True);
    }

    [TestCase(CellType.GrayAcid, CellAnimationType.Blinking)]
    [TestCase(CellType.PurpleAcid, CellAnimationType.Shimmer)]
    [TestCase(CellType.Lava, CellAnimationType.Molten)]
    [TestCase(CellType.XGreen, CellAnimationType.Prismatic)]
    [TestCase(CellType.Green, CellAnimationType.Faceted)]
    public void AnimationTypeIsAuthored(CellType type, CellAnimationType animation)
    {
        BlockDefinition block = BlockRegistry.Get(type);
        Assert.That(block.AnimationType, Is.EqualTo(animation));
    }

    // Дыхание красноскала назначает клиент: серверу остаётся None, а в строку
    // типа идёт код CellAnimationType.CrustLife.
    [Test]
    public void RedRockBreathesOnTheClient()
    {
        BlockDefinition redRock = BlockRegistry.Get(CellType.RedRock);
        Assert.That(redRock.AnimationType, Is.EqualTo(CellAnimationType.None));
        Assert.That(redRock.ClientAnimationType, Is.EqualTo(CellAnimationType.CrustLife));
        Assert.That(
            Kern.World.Terrain.TerrainCellData.AnimationCode(redRock),
            Is.EqualTo((uint)CellAnimationType.CrustLife));
    }

    // Туман назначает клиент: и черноскал, и красноскал гаснут в нём в чёрное
    // целиком — силуэт под туманом не остаётся ни у кого из них.
    [Test]
    public void BlackRockAndRedRockAreFog()
    {
        BlockDefinition blackRock = BlockRegistry.Get(CellType.BlackRock);
        BlockDefinition redRock = BlockRegistry.Get(CellType.RedRock);
        Assert.That(blackRock.ClientFog, Is.True);
        Assert.That(blackRock.ClientFogVisibility, Is.Zero);
        Assert.That(redRock.ClientFog, Is.True);
        Assert.That(redRock.ClientFogVisibility, Is.Zero);
    }

    // Описание клетки с сервера не отменяет клиентский туман и видимость
    // клетки под ним: они остаются от cells.json.
    [Test]
    public void ServerDescriptionKeepsClientFog()
    {
        BlockRegistry.Update update = BlockRegistry.Prepare(ServerDescriptions(), CellDecalMap.Empty);

        Assert.That(update.Array[(int)CellType.BlackRock].ClientFog, Is.True);
        Assert.That(update.Array[(int)CellType.RedRock].ClientFog, Is.True);
        Assert.That(update.Array[(int)CellType.RedRock].ClientFogVisibility, Is.Zero);
    }

    // Туман рисует только передний план: фон у клетки-тумана — ошибка конфига,
    // и упавшая проверка оставляет прежнюю таблицу.
    [Test]
    public void FogOutsideForegroundIsRejectedAndKeepsTheTable()
    {
        CellConfigurationPacket[] cells = ServerDescriptions();
        cells[(int)CellType.BlackRock] =
            Description(BlockRegistry.Get(CellType.BlackRock), CellRenderLayer.Background);

        Assert.That(
            () => BlockRegistry.Prepare(cells, CellDecalMap.Empty),
            Throws.TypeOf<InvalidDataException>());
        Assert.That(BlockRegistry.Get(CellType.BlackRock).DrawLayer, Is.EqualTo(CellDrawLayer.Foreground));
    }

    // Сервер повторяет текущую таблицу — как при входе в мир.
    private static CellConfigurationPacket[] ServerDescriptions()
    {
        var cells = new CellConfigurationPacket[(int)CellType.BlackRock + 1];
        for (int index = 0; index < cells.Length; index++)
        {
            if (BlockRegistry.TryGet((CellType)index, out BlockDefinition block))
            {
                cells[index] = Description(block);
            }
        }

        return cells;
    }

    private static CellConfigurationPacket Description(
        BlockDefinition block,
        CellRenderLayer? drawLayer = null) => new(
        Properties: (block.Passable ? CellConfigProperties.Passable : CellConfigProperties.None) |
            (block.Emission ? CellConfigProperties.Glowing : CellConfigProperties.None),
        DrawLayer: drawLayer ?? (CellRenderLayer)block.DrawLayer,
        Outline: (CellOutlineKind)block.Outline,
        ReliefGroup: block.ReliefGroup,
        AnimationType: block.AnimationType,
        AnimationPalette: block.AnimationPalette,
        FrameAnimationSpeed: block.FrameAnimationSpeed,
        MapColor: 0,
        TextureAnchor: (CellTextureAnchorKind)block.TextureAnchor);
}
