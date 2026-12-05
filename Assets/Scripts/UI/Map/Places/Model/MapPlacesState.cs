#nullable enable

using System;

namespace Kern.UI.Map;

/// <summary>
/// Места мира, общие для карты мира и миникарты: метки игрока и включённые слои.
/// Модель одна — правит её карта (панель «Места», файл-спутник кэша), а миникарта читает
/// её и перерисовывает свои точки по событиям. Без UI.
/// </summary>
public sealed class MapPlacesState
{
    public MapMarks Marks { get; } = new();

    public MapLayers Layers { get; private set; } = MapLayers.All;

    /// <summary>Слои сменились: карта перерисовывает слои, миникарта — точки.</summary>
    public event Action? LayersChanged;

    public bool IsVisible(MapLayers layer) => (Layers & layer) != 0;

    public void SetLayers(MapLayers layers)
    {
        if (layers == Layers)
        {
            return;
        }

        Layers = layers;
        LayersChanged?.Invoke();
    }
}
