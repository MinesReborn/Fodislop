#nullable enable

using System;
using System.Collections.Generic;
using Kern.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Map;

/// <summary>
/// Слой меток на поле карты (макет .map-pins): по пину на метку, расставляются по виду карты.
/// Пин — кнопка «точка + подпись»; подпись читается при любом масштабе, как в макете.
/// Пины за краем поля скрываются с запасом, чтобы подпись не срезалась раньше времени.
/// </summary>
internal sealed class WorldMapPinLayer : IDisposable
{
    private const float EdgeMargin = 40f;
    private const float PositionWriteEpsilon = 0.5f;

    private readonly VisualElement _root;
    private readonly Dictionary<int, Pin> _pins = new();
    private readonly Action<MapMark> _clicked;
    private int _selectedId;
    private float _lastWidth = -1f;
    private float _lastHeight = -1f;

    private sealed class Pin
    {
        public required Button Element;
        public required Label Name;
        public required Action Click;
        public float LastLeft = float.MinValue;
        public float LastTop = float.MinValue;
        public bool LastVisible;
        public MapMark Mark = null!;
    }

    public WorldMapPinLayer(Action<MapMark> clicked)
    {
        _clicked = clicked;
        _root = new VisualElement { name = "WorldMapPins", pickingMode = PickingMode.Ignore };
        _root.AddToClassList("map-pins");
    }

    /// <summary>Сам слой указатель не ловит — ловят только пины.</summary>
    public VisualElement Element => _root;

    /// <summary>Событие пришло с пина: клик выбирает метку, а не клетку под ней.</summary>
    public bool Contains(VisualElement? element) =>
        element != null && (_root == element || _root.Contains(element));

    internal static string ColorClass(byte colorIndex) => "map-color--c" + colorIndex;

    /// <summary>Создаёт, обновляет и убирает пины по текущему списку меток.</summary>
    public void Sync(IReadOnlyList<MapMark> marks)
    {
        HashSet<int> alive = new();
        foreach (MapMark mark in marks)
        {
            alive.Add(mark.Id);
            if (!_pins.TryGetValue(mark.Id, out Pin? pin))
            {
                pin = CreatePin(mark);
                _pins[mark.Id] = pin;
            }

            // Модель переименовывает и перекрашивает метку на месте (тот же экземпляр),
            // поэтому сравнивать «изменилась ли» бессмысленно: подпись и цвет обновляем
            // всегда — присваивание неизменённого текста и EnableInClassList без
            // изменения ничего не перекладывают.
            pin.Mark = mark;
            pin.Name.text = mark.Name;
            ApplyColor(pin.Element, mark.ColorIndex);
        }

        List<int> removed = new();
        foreach (int id in _pins.Keys)
        {
            if (!alive.Contains(id))
            {
                removed.Add(id);
            }
        }

        foreach (int id in removed)
        {
            _pins[id].Element.RemoveFromHierarchy();
            _pins.Remove(id);
        }

        SetSelected(_selectedId);
    }

    public void SetSelected(int id)
    {
        _selectedId = id;
        foreach (KeyValuePair<int, Pin> pair in _pins)
        {
            pair.Value.Element.EnableInClassList("is-selected", pair.Key == id);
        }
    }

    /// <summary>Расставляет пины по текущему виду карты. Вызывается каждый кадр при открытом окне.</summary>
    public void SetView(in MapProjection.MapView view, float panelWidth, float panelHeight)
    {
        if (!view.IsValid || panelWidth <= 0f || panelHeight <= 0f)
        {
            return;
        }

        if (Mathf.Abs(panelWidth - _lastWidth) > 0.5f || Mathf.Abs(panelHeight - _lastHeight) > 0.5f)
        {
            _lastWidth = panelWidth;
            _lastHeight = panelHeight;
            foreach (Pin pin in _pins.Values)
            {
                pin.LastLeft = float.MinValue;
            }
        }

        foreach (Pin pin in _pins.Values)
        {
            Vector2 point = MapProjection.ServerCellCenterToPanel(
                pin.Mark.X, pin.Mark.Y, view, panelWidth, panelHeight);
            bool visible = MapProjection.IsVisibleOnPanel(point, panelWidth, panelHeight, EdgeMargin);
            if (visible != pin.LastVisible)
            {
                pin.LastVisible = visible;
                UIState.SetHidden(pin.Element, !visible);
            }

            if (!visible ||
                (Mathf.Abs(point.x - pin.LastLeft) <= PositionWriteEpsilon &&
                 Mathf.Abs(point.y - pin.LastTop) <= PositionWriteEpsilon))
            {
                continue;
            }

            pin.Element.style.left = point.x;
            pin.Element.style.top = point.y;
            pin.LastLeft = point.x;
            pin.LastTop = point.y;
        }
    }

    public void Dispose()
    {
        foreach (Pin pin in _pins.Values)
        {
            pin.Element.clicked -= pin.Click;
            pin.Element.RemoveFromHierarchy();
        }

        _pins.Clear();
        _root.RemoveFromHierarchy();
    }

    private Pin CreatePin(MapMark mark)
    {
        var dot = new VisualElement { name = "map-pin__dot", pickingMode = PickingMode.Ignore };
        dot.AddToClassList("map-pin__dot");
        dot.AddToClassList("map-pin__dot--mark");

        var name = new Label(mark.Name) { name = "map-pin__name", pickingMode = PickingMode.Ignore };
        name.AddToClassList("map-pin__name");

        var button = new Button { name = "map-pin", pickingMode = PickingMode.Position };
        button.AddToClassList("map-pin");
        button.Add(dot);
        button.Add(name);

        Action click = () => _clicked(mark);
        button.clicked += click;
        UIState.SetHidden(button, true);
        _root.Add(button);

        var pin = new Pin { Element = button, Name = name, Click = click, Mark = mark };
        ApplyColor(button, mark.ColorIndex);
        return pin;
    }

    // Цвет — на точке пина (класс палитры)
    private static void ApplyColor(VisualElement pin, byte colorIndex)
    {
        VisualElement? dot = pin.Q(className: "map-pin__dot");
        if (dot == null)
        {
            return;
        }

        for (byte i = 0; i < MapMarks.PaletteSize; i++)
        {
            dot.EnableInClassList(ColorClass(i), i == colorIndex);
        }
    }
}
