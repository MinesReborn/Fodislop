#nullable enable

using System.Collections.Generic;
using Kern.Game.Inventory;
using MinesServer.Data;

namespace Kern.Networking.Dummy;
public static class BuildingTemplates
{
    private static readonly Dictionary<BuildingType, PackBuilding> s_templates = new()
    {
        [BuildingType.Teleport] = new Teleport(),
        [BuildingType.Resp] = new RespawnStation(),
        [BuildingType.Up] = new UpgradeStation(),
        [BuildingType.Market] = new Market(),
        [BuildingType.Clans] = new ClansPack(),
        [BuildingType.Craft] = new Crafter(),
        [BuildingType.BombShop] = new BuildingShop(),
        [BuildingType.Gun] = new Gun(),
        [BuildingType.Storage] = new Storage(),
        [BuildingType.Science] = new NC(),
    };

    public static bool TryGet(BuildingType type, out PackBuilding? building) =>
        s_templates.TryGetValue(type, out building);

    // Дистанция якоря берётся из зеркала items.json (ServerPlacementCatalog),
    // чтобы реальный ответ Select и установка dummy не расходились между
    // собой и с сервером (Resp 2, Up 3 и т.д. по items.json).
    public static ushort GetAnchorDistance(BuildingType type) => type switch
    {
        BuildingType.Teleport => PlacementDistance(ItemType.Teleport),
        BuildingType.Resp => PlacementDistance(ItemType.Resp),
        BuildingType.Up => PlacementDistance(ItemType.Up),
        BuildingType.Market => PlacementDistance(ItemType.Market),
        BuildingType.Clans => PlacementDistance(ItemType.Clans),
        BuildingType.Craft => PlacementDistance(ItemType.Craft),
        BuildingType.BombShop => PlacementDistance(ItemType.BombShop),
        BuildingType.Gun => PlacementDistance(ItemType.Gun),
        BuildingType.Storage => PlacementDistance(ItemType.Storage),
        BuildingType.Science => PlacementDistance(ItemType.ScienceCentre),
        _ => 2,
    };

    private static ushort PlacementDistance(ItemType item) =>
        ServerPlacementCatalog.TryGet(item, out ServerPlacementCatalog.Entry entry)
            ? (ushort)entry.AnchorDistance
            : (ushort)2;
}
