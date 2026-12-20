#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Models;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Core.Interfaces;

/// <summary>
/// Здание, о котором клиент уже узнал от сервера (пакет BuildingPacket).
/// Такие здания — единственные, что можно показывать на карте: пакет района
/// приходит пачками на каждый шаг робота и покрывает только окрестность, поэтому
/// «известное» означает «виденное». Владельца пакет не несёт — только клан.
/// Эффект — блок круга поражения из пакета спавна (RadiusHalfCells → радиус
/// клеток); у зданий без зоны — null.
/// </summary>
public readonly record struct KnownBuilding(Vector2Int Cell, BuildingType Type, byte Variant, byte Clan, ItemEffect? Effect = null);

/// <summary>Снимок зданий, известных клиенту на данный момент.</summary>
public interface IKnownBuildingsReader
{
    IReadOnlyCollection<KnownBuilding> Snapshot();
}

/// <summary>Состав известных зданий изменился: новое здание, снятое, новые данные или сброс
/// на WorldInit. Повторные пакеты по уже известному зданию без изменений событие не поднимают.</summary>
public interface IKnownBuildingsChanges
{
    event Action? Changed;
}
