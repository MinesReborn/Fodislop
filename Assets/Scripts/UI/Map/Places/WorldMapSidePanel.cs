#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.UI.Input;
using Kern.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Map;

/// <summary>
/// Боковая панель карты мира (макет .map-side): «Показывать» — слои со знаком слоя, «Места» —
/// метки игрока и известные здания, редактор выбранной метки — имя, цвет, подтвердить, удалить.
/// Панель только показывает данные моделей и сообщает о действиях наверх.
/// </summary>
internal sealed class WorldMapSidePanel : IDisposable
{
    /// <summary>Строк зданий не больше: сотни известных зданий не должны плодить элементы.</summary>
    private const int MaxBuildingRows = 200;

    // Знак слоя в «Показывать» (макет: label.check > i.pin-dot) — тот же, что на поле карты
    private static readonly string[] LayerDotClasses =
    {
        "map-filter-dot--mark",
        "map-filter-dot--build",
        "map-filter-dot--line",
        "map-filter-dot--ring",
    };

    private readonly ILocalizationService _loc;
    private readonly UIInputManager _uiInput;
    private readonly Toggle[] _layerToggles = new Toggle[(int)MapLayerIndex.Count];
    private readonly VisualElement _places;
    private readonly VisualElement _markEditor;
    private readonly TextField _markName;
    private readonly VisualElement _markColors;
    private readonly Button _markConfirm;
    private readonly Button _markDelete;
    private readonly List<Button> _colorButtons = new();
    private readonly List<VisualElement> _rows = new();

    private MapMarks? _marks;
    private IReadOnlyList<KnownBuilding> _buildings = Array.Empty<KnownBuilding>();
    private IKnownBuildingsReader? _buildingReader;
    private IKnownBuildingsChanges? _buildingChanges;
    private int _selectedMarkId;
    private bool _rebuildScheduled;

    /// <summary>Слой включён или выключен: какой слой и его новое состояние.</summary>
    public event Action<MapLayers, bool>? LayerToggled;

    /// <summary>Клик по строке места или клавише «Показать»: показать эту клетку на поле карты.</summary>
    public event Action<Vector2Int>? PlaceActivated;

    public WorldMapSidePanel(VisualElement root, ILocalizationService loc, UIInputManager uiInput)
    {
        _loc = loc;
        _uiInput = uiInput;
        _layerToggles[(int)MapLayerIndex.Marks] = Require<Toggle>(root, "WorldMapLayerMarks");
        _layerToggles[(int)MapLayerIndex.Buildings] = Require<Toggle>(root, "WorldMapLayerBuildings");
        _layerToggles[(int)MapLayerIndex.TeleportLines] = Require<Toggle>(root, "WorldMapLayerTeleportLines");
        _layerToggles[(int)MapLayerIndex.GunRadii] = Require<Toggle>(root, "WorldMapLayerGunRadii");
        _places = Require<VisualElement>(root, "WorldMapPlaces");
        _markEditor = Require<VisualElement>(root, "WorldMapMarkEditor");
        _markName = Require<TextField>(root, "WorldMapMarkName");
        _markColors = Require<VisualElement>(root, "WorldMapMarkColors");
        _markConfirm = Require<Button>(root, "WorldMapMarkConfirmButton");
        _markDelete = Require<Button>(root, "WorldMapMarkDeleteButton");

        for (int i = 0; i < _layerToggles.Length; i++)
        {
            MapLayers layer = (MapLayers)(1 << i);
            _layerToggles[i].RegisterValueChangedCallback(evt => LayerToggled?.Invoke(layer, evt.newValue));

            // Знак слоя — между галочкой и подписью
            var dot = new VisualElement { name = "WorldMapLayerDot", pickingMode = PickingMode.Ignore };
            dot.AddToClassList("map-filter-dot");
            dot.AddToClassList(LayerDotClasses[i]);
            _layerToggles[i].Q(className: Toggle.inputUssClassName)?.Insert(1, dot);
        }

        // Печать в имени: пока поле в фокусе, игровые клавиши молчат (UIInputManager).
        // Enter применяет имя, Esc возвращает прежнее — и поле покидается на следующем кадре:
        // в этом кадре флаг ещё держит хоткеи, которые читают клавиши из Update.
        // FocusIn/FocusOut, а не Focus/Blur: фокус держит внутренний текстовый элемент поля,
        // до самого поля доходят только всплывающие события.
        _markName.RegisterCallback<FocusInEvent>(_ => _uiInput.IsTextInputFocused = true);
        _markName.RegisterCallback<FocusOutEvent>(_ =>
        {
            _uiInput.IsTextInputFocused = false;
            CommitName();
        });
        _markName.RegisterCallback<KeyDownEvent>(evt =>
        {
            if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
            {
                CommitName();
                LeaveNameField();
                evt.StopPropagation();
            }
            else if (evt.keyCode == KeyCode.Escape)
            {
                RestoreName();
                _uiInput.ConsumeEscape();
                LeaveNameField();
                evt.StopPropagation();
            }
        });

        // «Подтвердить» применяет имя из поля сразу, не дожидаясь ухода из поля
        // (Enter делает то же); FocusOut повторно применит то же имя — без события.
        _markConfirm.clicked += () =>
        {
            CommitName();
            LeaveNameField();
        };
        _markDelete.clicked += () => _marks?.Remove(_selectedMarkId);

        // Ряд цветов: по кнопке-квадрату на каждый цвет палитры.
        for (byte color = 0; color < MapMarks.PaletteSize; color++)
        {
            byte captured = color;
            var swatch = new Button { name = "map-mark-color", pickingMode = PickingMode.Position };
            swatch.AddToClassList("map-mark-color");
            swatch.AddToClassList(WorldMapPinLayer.ColorClass(captured));
            swatch.clicked += () => _marks?.SetColor(_selectedMarkId, captured);
            _markColors.Add(swatch);
            _colorButtons.Add(swatch);
        }

        UIState.SetHidden(_markEditor, true);

        // Строки «Места» собираются кодом: при смене языка имена зданий и подпись «Метка N» — заново
        _loc.OnLanguageChanged += RebuildPlaces;
    }

    public void SetLayers(MapLayers layers)
    {
        for (int i = 0; i < _layerToggles.Length; i++)
        {
            _layerToggles[i].SetValueWithoutNotify((layers & (MapLayers)(1 << i)) != 0);
        }
    }

    /// <summary>Подписывает панель на модель меток и источник известных зданий.</summary>
    public void Bind(MapMarks marks, IKnownBuildingsReader buildings, IKnownBuildingsChanges changes)
    {
        _marks = marks;
        _buildingReader = buildings;
        _buildingChanges = changes;
        marks.Changed += OnMarksChanged;
        changes.Changed += OnBuildingsChanged;
        SchedulePlacesRebuild();
        RebuildPlaces();
    }

    public void SelectMark(int id)
    {
        _selectedMarkId = id;
        RefreshEditor();
        RefreshRowSelection();
    }

    // Карта закрылась или панель разбирается: флаг гаснет здесь же — скрытое поле может
    // не прислать FocusOut, а по флагу игровые клавиши стоят.
    public void ReleaseNameFocus()
    {
        _uiInput.IsTextInputFocused = false;
        BlurNameField();
    }

    public void Dispose()
    {
        ReleaseNameFocus();
        _loc.OnLanguageChanged -= RebuildPlaces;

        if (_marks != null)
        {
            _marks.Changed -= OnMarksChanged;
            _marks = null;
        }

        if (_buildingChanges != null)
        {
            _buildingChanges.Changed -= OnBuildingsChanged;
            _buildingChanges = null;
        }

        _buildingReader = null;
        foreach (VisualElement row in _rows)
        {
            row.RemoveFromHierarchy();
        }

        _rows.Clear();
    }

    private void OnMarksChanged()
    {
        SchedulePlacesRebuild();
        RefreshEditor();
    }

    private void OnBuildingsChanged() => SchedulePlacesRebuild();

    // Пакеты зданий приходят пачками (ResendPacks шлёт весь район): список перестраивается
    // один раз за кадр, а не на каждый пакет.
    private void SchedulePlacesRebuild()
    {
        if (_rebuildScheduled)
        {
            return;
        }

        _rebuildScheduled = true;
        _places.schedule.Execute(() =>
        {
            _rebuildScheduled = false;
            _buildings = OrderBuildings(_buildingReader?.Snapshot() ?? Array.Empty<KnownBuilding>());
            RebuildPlaces();
        });
    }

    // Снимок — всегда копия: Snapshot() отдаёт живое представление словаря. Порядок устойчив
    // (тип, затем координаты): пакеты приходят вперемешку, строки не должны прыгать.
    private static List<KnownBuilding> OrderBuildings(IReadOnlyCollection<KnownBuilding> snapshot)
    {
        var ordered = new List<KnownBuilding>(snapshot);
        // Тип — по числу: без упаковки перечисления в сравнении
        ordered.Sort(static (a, b) => a.Type != b.Type
            ? ((ushort)a.Type).CompareTo((ushort)b.Type)
            : a.Cell.x != b.Cell.x
                ? a.Cell.x.CompareTo(b.Cell.x)
                : a.Cell.y.CompareTo(b.Cell.y));
        return ordered;
    }

    /// <summary>Места: сначала метки, потом известные здания (не больше MaxBuildingRows строк).</summary>
    private void RebuildPlaces()
    {
        foreach (VisualElement row in _rows)
        {
            row.RemoveFromHierarchy();
        }

        _rows.Clear();

        if (_marks != null)
        {
            foreach (MapMark mark in _marks.Marks)
            {
                VisualElement row = BuildMarkRow(mark);
                _places.Add(row);
                _rows.Add(row);
            }
        }

        int built = 0;
        foreach (KnownBuilding building in _buildings)
        {
            if (built >= MaxBuildingRows)
            {
                break;
            }

            BuildingMarkKind kind = MapBuildingGeometry.KindOf(building.Type);
            if (kind == BuildingMarkKind.None)
            {
                continue;
            }

            VisualElement row = BuildBuildingRow(building, kind);
            _places.Add(row);
            _rows.Add(row);
            built++;
        }

        RefreshRowSelection();
    }

    private VisualElement BuildMarkRow(MapMark mark)
    {
        var row = new Button { pickingMode = PickingMode.Position };
        row.AddToClassList("map-place");
        row.userData = mark.Id;
        var dot = new VisualElement { pickingMode = PickingMode.Ignore };
        dot.AddToClassList("map-place__dot");
        dot.AddToClassList("map-place__dot--mark");
        dot.AddToClassList(WorldMapPinLayer.ColorClass(mark.ColorIndex));
        row.Add(dot);
        row.Add(PlaceLabel(mark.Name, "map-place__name"));
        row.Add(PlaceLabel(Coordinates(mark.X, mark.Y), "map-place__coords"));
        Vector2Int cell = new(mark.X, mark.Y);
        int id = mark.Id;
        row.clicked += () =>
        {
            SelectMark(id);
            PlaceActivated?.Invoke(cell);
        };
        return row;
    }

    private VisualElement BuildBuildingRow(KnownBuilding building, BuildingMarkKind kind)
    {
        var row = new Button { pickingMode = PickingMode.Position };
        row.AddToClassList("map-place");
        row.userData = -1;
        var dot = new VisualElement { pickingMode = PickingMode.Ignore };
        dot.AddToClassList("map-place__dot");
        // Форма: ромб у респауна, квадрат у остальных; цвет — свой на тип (.map-kind--*, поздние правила)
        dot.AddToClassList(kind == BuildingMarkKind.Respawn ? "map-place__dot--spawn" : "map-place__dot--build");
        dot.AddToClassList("map-kind--" + KindKey(kind));
        row.Add(dot);
        row.Add(PlaceLabel(KindName(kind), "map-place__name"));
        row.Add(PlaceLabel(Coordinates(building.Cell.x, building.Cell.y), "map-place__coords"));
        Vector2Int cell = building.Cell;
        row.clicked += () => PlaceActivated?.Invoke(cell);
        return row;
    }

    private static Label PlaceLabel(string text, string className)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList(className);
        return label;
    }

    private void RefreshEditor()
    {
        MapMark? mark = _marks?.Find(_selectedMarkId);
        UIState.SetHidden(_markEditor, mark == null);
        if (mark == null)
        {
            return;
        }

        if (!IsNameFocused() && _markName.text != mark.Name)
        {
            _markName.SetValueWithoutNotify(mark.Name);
        }

        for (int i = 0; i < _colorButtons.Count; i++)
        {
            _colorButtons[i].EnableInClassList("is-selected", i == mark.ColorIndex);
        }
    }

    private void RefreshRowSelection()
    {
        foreach (VisualElement row in _rows)
        {
            row.EnableInClassList("is-selected", row.userData is int id && id == _selectedMarkId);
        }
    }

    private void CommitName()
    {
        if (_marks != null)
        {
            _marks.Rename(_selectedMarkId, _markName.text);
        }
    }

    private void RestoreName()
    {
        if (_marks?.Find(_selectedMarkId) is { } mark)
        {
            _markName.SetValueWithoutNotify(mark.Name);
        }
    }

    // Поле покидается на следующем обновлении панели, а не в обработчике клавиши: флаг
    // фокуса должен продержаться до конца кадра.
    private void LeaveNameField() => _markName.schedule.Execute(BlurNameField);

    // Фокус держит внутренний текстовый элемент поля (delegatesFocus), а не само поле
    private bool IsNameFocused() =>
        _markName.focusController?.focusedElement is VisualElement focused &&
        (focused == _markName || _markName.Contains(focused));

    private void BlurNameField()
    {
        if (IsNameFocused())
        {
            _markName.focusController!.focusedElement!.Blur();
        }
    }

    // Имена категорий — как в окне «Мои здания» на сервере (BuildingsScreen.BuildingInfo)
    private string KindName(BuildingMarkKind kind) => _loc.Get("hud.map.kind." + KindKey(kind));

    // Суффикс категории: ключ локали hud.map.kind.<суффикс> и класс цвета .map-kind--<суффикс>
    internal static string KindKey(BuildingMarkKind kind) => kind switch
    {
        BuildingMarkKind.Respawn => "respawn",
        BuildingMarkKind.Teleport => "teleport",
        BuildingMarkKind.Gun => "gun",
        BuildingMarkKind.Market => "market",
        BuildingMarkKind.Storage => "storage",
        BuildingMarkKind.Craft => "craft",
        BuildingMarkKind.BombShop => "bomb_shop",
        BuildingMarkKind.Upgrade => "upgrade",
        BuildingMarkKind.Science => "science",
        BuildingMarkKind.Beacon => "beacon",
        BuildingMarkKind.Clan => "clan",
        BuildingMarkKind.Observatory => "observatory",
        BuildingMarkKind.WorkCenter => "work_center",
        _ => "other",
    };

    internal static string Coordinates(int x, int y) => x + ":" + y;

    private static T Require<T>(VisualElement root, string name) where T : VisualElement =>
        root.Q<T>(name) ?? throw new InvalidOperationException(
            $"[WorldMap] Side panel element '{name}' is missing from PlayerHUD.uxml.");

    /// <summary>Порядок слоёв в «Показывать»; бит слоя в MapLayers — единица, сдвинутая на индекс.</summary>
    private enum MapLayerIndex : byte
    {
        Marks,
        Buildings,
        TeleportLines,
        GunRadii,
        Count,
    }
}
