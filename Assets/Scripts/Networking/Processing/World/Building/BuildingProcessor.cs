#nullable enable

using System;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets.World;

namespace Kern.Networking.Processing;

public sealed class BuildingProcessor :
    IPacketProcessor<BuildingPacket>,
    IPacketProcessor<RemoveBuildingPacket>
{
    private readonly IBuildingService _buildingManager;

    public BuildingProcessor(IBuildingService buildingManager)
    {
        _buildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
    }

    // Радиус кольца едет с самим зданием (EffectShape = Circle, значение
    // из items.json Effect пушки на сервере); CenterDistance для стоящего
    // пака не существует, поэтому в ItemEffect он нулевой.
    public void Process(BuildingPacket packet)
    {
        ItemEffect? effect = packet.EffectShape == BuildingEffectShape.Circle
            ? new ItemEffect(packet.RadiusHalfCells * 0.5f, packet.DiffCells, CenterDistance: 0)
            : null;
        _buildingManager.AddOrUpdateBuilding(packet.X, packet.Y, packet.BuildingCode, packet.Variant, packet.LinkedClan, effect);
    }

    public void Process(RemoveBuildingPacket packet) =>
        _buildingManager.RemoveBuilding(packet.X, packet.Y);
}
