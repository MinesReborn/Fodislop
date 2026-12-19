#nullable enable

using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Lifecycle;
using Kern.Core.Models;
using Kern.World;
using UnityEngine;
using MinesServer.Data;

namespace Kern.Game.Entities.Buildings;

// Чистый сервис контейнера (docs/architecture/SCENE_STANDARD.md §1): здания создаются фабрикой
// под Runtime/Buildings, сам сервис объекта на сцене не имеет.
// Кроме сущностей сервис хранит снимок данных каждого известного здания:
// карта читает его (IKnownBuildingsReader), не трогая объекты сцены.
public sealed class BuildingManager : IBuildingService, IKnownBuildingsReader, IKnownBuildingsChanges
{
    private const string TAG = "[BuildingManager]";
    private readonly IMapDataProvider _mapDataProvider;
    private readonly ISceneObjectFactory _sceneObjects;
    private readonly Dictionary<Vector2Int, Building> _buildings = new();
    private readonly Dictionary<Vector2Int, KnownBuilding> _known = new();

    // System.Action полностью: с using System имя Object в этом файле стало бы неоднозначным с UnityEngine.Object
    public event System.Action? Changed;

    public BuildingManager(IMapDataProvider mapDataProvider, ISceneObjectFactory sceneObjects)
    {
        _mapDataProvider = mapDataProvider;
        _sceneObjects = sceneObjects;
    }

    public IReadOnlyCollection<KnownBuilding> Snapshot() => _known.Values;

    public void AddOrUpdateBuilding(ushort x, ushort y, BuildingType buildingType, byte variant, byte linkedClan, ItemEffect? effect)
    {
        var pos = new Vector2Int(x, y);
        var info = new KnownBuilding(pos, buildingType, variant, linkedClan, effect);
        // Пакеты района приходят пачками на каждый шаг робота и почти всегда повторяют
        // уже известное здание без изменений. Событие — только на фактическом изменении
        // (новое здание, снятое, новые данные), иначе карта и миникарта перестраиваются
        // без причины.
        bool knownChanged = !_known.TryGetValue(pos, out KnownBuilding previous) || previous != info;
        _known[pos] = info;
        if (knownChanged)
        {
            Changed?.Invoke();
        }

        if (_buildings.TryGetValue(pos, out Building? building))
        {
            building.Initialize(buildingType, variant, linkedClan, pos, effect);
            return;
        }

        building = _sceneObjects.Create<Building>($"Building_{x}_{y}", RuntimeOwner.Buildings);
        building.transform.position = WorldCoordinateConverter.ServerToUnityPos(x, y, _mapDataProvider.WorldHeight);
        building.Initialize(buildingType, variant, linkedClan, pos, effect);
        _buildings[pos] = building;
    }

    public void RemoveBuilding(ushort x, ushort y)
    {
        var pos = new Vector2Int(x, y);
        bool wasKnown = _known.Remove(pos);
        if (_buildings.TryGetValue(pos, out Building? building))
        {
            Object.Destroy(building.gameObject);
            _buildings.Remove(pos);
        }
        else
        {
            Debug.LogWarning($"{TAG} RemoveBuilding: no building at ({x},{y})");
        }

        if (wasKnown)
        {
            Changed?.Invoke();
        }
    }

    public void ClearAllBuildings()
    {
        int count = _buildings.Count;
        foreach (Building building in _buildings.Values)
        {
            if (building != null)
            {
                Object.Destroy(building.gameObject);
            }
        }

        _buildings.Clear();
        bool hadKnown = _known.Count > 0;
        _known.Clear();
        Debug.Log($"{TAG} Cleared {count} buildings");
        if (hadKnown)
        {
            Changed?.Invoke();
        }
    }
}
