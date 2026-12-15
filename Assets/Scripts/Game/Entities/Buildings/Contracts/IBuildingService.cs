#nullable enable

using Kern.Core.Models;
using MinesServer.Data;

namespace Kern.Core.Interfaces;
public interface IBuildingService
{
    void AddOrUpdateBuilding(ushort x, ushort y, BuildingType buildingType, byte variant, byte linkedClan, ItemEffect? effect);
    void RemoveBuilding(ushort x, ushort y);
    void ClearAllBuildings();
}
