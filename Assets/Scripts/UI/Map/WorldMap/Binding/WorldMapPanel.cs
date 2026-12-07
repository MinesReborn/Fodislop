#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.UI.Controls;
using Kern.UI.Input;
using UnityEngine;
using UnityEngine.UIElements;

using Kern.UI.Screens;

namespace Kern.UI.Map;

/// <summary>Owns WorldMap's UI Toolkit bindings and presentation-only panel state.</summary>
internal sealed class WorldMapPanel : IDisposable
{
    private const float PositionWriteEpsilon = 0.5f;
    private const float NoticeSeconds = 1.5f;

    private UIDocument? _document;
    private VisualElement? _overlay;
    private VisualElement? _playerMarker;
    private Image? _image;
    private Image? _pathOverlay;
    private Button? _closeButton;
    private Button? _followButton;
    private EventCallback<WheelEvent>? _wheelCallback;
    private EventCallback<GeometryChangedEvent>? _geometryCallback;
    private Action _closeRequested = null!;
    private Action _followPlayer = null!;
    private Action? _geometryChanged;
    private bool _bindingFailureReported;
    private float _lastMarkerLeft = float.MinValue;
    private float _lastMarkerTop = float.MinValue;

    // Плашка координат в шапке (макет .map-coords): клетка под курсором, вне карты — позиция игрока
    private Label? _coords;
    private Label? _scale;
    private float _shownScale = -1f;
    private EventCallback<PointerMoveEvent>? _pointerMoveCallback;
    private EventCallback<PointerLeaveEvent>? _pointerLeaveCallback;
    private Vector2Int? _playerCell;
    private Vector2Int? _shownCell;
    private float _viewCenterX;
    private float _viewCenterY;
    private float _cellsPerPixel;
    private int _texWidth;
    private int _texHeight;

    private WorldMapGridLayer? _grid;
    private WorldMapPinLayer? _pins;
    private WorldMapBuildingLayer? _buildings;
    private WorldMapSidePanel? _side;
    private KernContextMenu? _menu;
    private Label? _notice;
    private float _noticeUntil;
    private MapLayers _layers = MapLayers.All;

    // Инструмент «Моя метка» (макет #mapMark): включает установку, следующий клик по карте ставит метку
    private Button? _markButton;

    private Button? _zoomInButton;
    private Button? _zoomOutButton;
    private Action? _zoomIn;
    private Action? _zoomOut;

    public VisualElement? Overlay => _overlay;

    public Image? Image => _image;

    /// <summary>Прозрачный слой поверх карты: нить клик-маршрута.</summary>
    public Image? PathOverlay => _pathOverlay;

    public bool IsBound => _overlay != null && _image != null;

    public bool IsDocumentDisabled => _document != null && !_document.enabled;

    public bool IsMarking { get; private set; }

    public bool IsMenuOpen => _menu?.IsOpen == true;

    public bool TryBind(
        UIDocument? document,
        Action closeRequested,
        Action followPlayer,
        Action zoomIn,
        Action zoomOut,
        EventCallback<WheelEvent> wheelCallback,
        Action? geometryChanged = null)
    {
        if (IsBound)
        {
            return true;
        }

        _document = document;
        if (_document == null)
        {
            ReportBindingFailure("World map panel cannot bind because its UIDocument was not injected.");
            return false;
        }

        if (_document.rootVisualElement.panel == null)
        {
            // Панель ещё не привязана к UI Toolkit; WorldMapRenderer подписывается на AttachToPanelEvent и повторит привязку.
            return false;
        }

        VisualElement? overlay = _document.rootVisualElement.Q<VisualElement>("WorldMapOverlay");
        if (overlay == null)
        {
            ReportBindingFailure("World map panel cannot bind because WorldMapOverlay is missing from its UIDocument.");
            return false;
        }

        Image? image = overlay.Q<Image>("WorldMapImage");
        Button? closeButton = overlay.Q<Button>("WorldMapCloseButton");
        Button? followButton = overlay.Q<Button>("WorldMapFollowPlayerButton");
        Button? zoomInButton = overlay.Q<Button>("WorldMapZoomInButton");
        Button? zoomOutButton = overlay.Q<Button>("WorldMapZoomOutButton");
        Label? coords = overlay.Q<Label>("WorldMapCoords");
        Label? scale = overlay.Q<Label>("WorldMapScale");
        Button? markButton = overlay.Q<Button>("WorldMapMarkButton");
        VisualElement? side = overlay.Q<VisualElement>("WorldMapSide");
        Label? notice = overlay.Q<Label>("WorldMapNotice");
        if (image == null || closeButton == null || followButton == null ||
            zoomInButton == null || zoomOutButton == null || coords == null || scale == null ||
            markButton == null || side == null || notice == null)
        {
            ReportBindingFailure(
                "World map panel cannot bind because a required map control is missing.");
            return false;
        }

        _overlay = overlay;
        _playerMarker = overlay.Q<VisualElement>("WorldMapPlayerMarker");
        _image = image;
        _closeButton = closeButton;
        _followButton = followButton;
        _coords = coords;
        _scale = scale;
        _markButton = markButton;
        _notice = notice;
        _markButton.clicked += ToggleMarking;
        _image.image = null;
        _pointerMoveCallback = evt => ShowCellUnderPointer(evt.localPosition);
        _pointerLeaveCallback = _ => ShowCell(_playerCell);
        _image.RegisterCallback(_pointerMoveCallback);
        _image.RegisterCallback(_pointerLeaveCallback);

        // Прозрачный слой поверх карты: нить клик-маршрута рисуется в отдельной
        // текстуре, чтобы не вмешиваться в инкрементальный рендер самой карты.
        _pathOverlay = new Image { name = "WorldMapPathOverlay", pickingMode = PickingMode.Ignore };
        _pathOverlay.style.position = Position.Absolute;
        _pathOverlay.style.left = 0f;
        _pathOverlay.style.top = 0f;
        _pathOverlay.style.width = Length.Percent(100f);
        _pathOverlay.style.height = Length.Percent(100f);
        image.Add(_pathOverlay);
        _grid = new WorldMapGridLayer();
        image.Add(_grid.Element);

        // Слои места: значки зданий, линии телепортов, радиусы пушек; поверх — пины меток.
        _buildings = new WorldMapBuildingLayer();
        image.Add(_buildings.Element);

        _closeRequested = closeRequested;
        _followPlayer = followPlayer;
        _closeButton.clicked += _closeRequested;
        _followButton.clicked += _followPlayer;
        _zoomInButton = zoomInButton;
        _zoomOutButton = zoomOutButton;
        _zoomIn = zoomIn;
        _zoomOut = zoomOut;
        _zoomInButton.clicked += _zoomIn;
        _zoomOutButton.clicked += _zoomOut;
        _wheelCallback = wheelCallback;
        _geometryChanged = geometryChanged;
        if (_geometryChanged != null)
        {
            _geometryCallback = _ => _geometryChanged();
            _image.RegisterCallback(_geometryCallback);
        }

        _bindingFailureReported = false;
        _document.rootVisualElement.RegisterCallback(
            _wheelCallback,
            TrickleDown.TrickleDown);
        return true;
    }

    /// <summary>
    /// Собирает часть карты, которой нужны сервисы: панель «Места», пины меток и меню.
    /// Вызывается после привязки: модели известны рендереру, панели — нет.
    /// </summary>
    public void AttachPlaces(
        UIInputManager uiInput,
        ILocalizationService loc,
        MapMarks marks,
        IKnownBuildingsReader buildings,
        IKnownBuildingsChanges changes,
        Action<MapMark> markClicked)
    {
        VisualElement? side = _overlay?.Q<VisualElement>("WorldMapSide");
        if (side == null || _image == null)
        {
            return;
        }

        _side?.Dispose();
        _side = new WorldMapSidePanel(side, loc, uiInput);
        _side.Bind(marks, buildings, changes);

        _pins?.Dispose();
        _pins = new WorldMapPinLayer(markClicked);
        _image.Add(_pins.Element);

        _menu ??= new KernContextMenu(_overlay!);
    }

    public WorldMapSidePanel? Side => _side;

    /// <summary>Векторный слой известных зданий, линий телепортов и радиусов пушек.</summary>
    public WorldMapBuildingLayer? Buildings => _buildings;

    /// <summary>Событие поля карты пришло с пина метки: пин сам обрабатывает клик.</summary>
    public bool IsPinTarget(VisualElement? target) => _pins?.Contains(target) == true;

    public void Show()
    {
        if (_overlay != null)
        {
            UIState.Show(_overlay);
        }
    }

    public void Hide()
    {
        _menu?.Close();
        _side?.ReleaseNameFocus();
        if (_overlay != null)
        {
            UIState.Hide(_overlay);
        }
    }

    /// <summary>Закрывает контекстное меню карты. True — меню было открыто, Esc потрачен на него.</summary>
    public bool CloseContextMenu()
    {
        if (_menu is not { IsOpen: true })
        {
            return false;
        }

        _menu.Close();
        return true;
    }

    /// <summary>Меню у курсора карты (координаты панели): копировать координаты клетки, поставить метку.</summary>
    public void OpenContextMenu(
        Vector2 panelPosition,
        Vector2Int cell,
        string copyLabel,
        string markLabel,
        Action<Vector2Int> copyCoordinates,
        Action<Vector2Int> placeMark)
    {
        if (_menu == null)
        {
            return;
        }

        _menu.Open(panelPosition, new[]
        {
            new ContextMenuItem(copyLabel, () => copyCoordinates(cell)),
            new ContextMenuItem(markLabel, () => placeMark(cell)),
        });
    }

    /// <summary>Ярлык «Скопировано x:y» у поля карты; гаснет сам, без анимации.</summary>
    public void ShowNotice(string text, float now)
    {
        if (_notice == null)
        {
            return;
        }

        _notice.text = text;
        UIState.SetHidden(_notice, false);
        _noticeUntil = now + NoticeSeconds;
    }

    public void TickNotice(float now)
    {
        if (_notice != null && _noticeUntil > 0f && now >= _noticeUntil)
        {
            _noticeUntil = 0f;
            UIState.SetHidden(_notice, true);
        }
    }

    public void UpdatePlayerMarker(
        ILocalPlayer? player,
        float viewCenterX,
        float viewCenterY,
        float cellsPerPixel,
        int texWidth,
        int texHeight,
        bool blinkVisible)
    {
        if (player is { HasServerPosition: true })
        {
            Vector2Int position = player.Position;
            if (_playerCell != position)
            {
                bool followingPlayer = _shownCell == _playerCell;
                _playerCell = position;
                if (followingPlayer)
                {
                    ShowCell(position);
                }
            }

            UpdatePlayerMarker(
                position.x,
                position.y,
                viewCenterX,
                viewCenterY,
                cellsPerPixel,
                texWidth,
                texHeight,
                blinkVisible);
        }
        else
        {
            HidePlayerMarker();
        }
    }

    public void UpdatePlayerMarker(
        float playerX,
        float playerY,
        float viewCenterX,
        float viewCenterY,
        float cellsPerPixel,
        int texWidth,
        int texHeight,
        bool blinkVisible)
    {
        // Вид карты нужен и плашке координат: по нему клетка под курсором
        _viewCenterX = viewCenterX;
        _viewCenterY = viewCenterY;
        _cellsPerPixel = cellsPerPixel;
        _texWidth = texWidth;
        _texHeight = texHeight;
        ShowScale();
        var view = new MapProjection.MapView(viewCenterX, viewCenterY, cellsPerPixel, texWidth, texHeight);
        _grid?.SetView(viewCenterX, viewCenterY, cellsPerPixel, texWidth, texHeight);
        if (_image != null)
        {
            Rect r = _image.layout;
            _pins?.SetView(view, r.width, r.height);
            _buildings?.SetView(view);
        }

        if (_playerMarker == null)
        {
            return;
        }

        if (!blinkVisible || (_image != null && (_image.layout.width <= 0f || _image.layout.height <= 0f)))
        {
            UIState.SetHidden(_playerMarker, true);
            return;
        }

        float halfW = texWidth * 0.5f * cellsPerPixel;
        float halfH = texHeight * 0.5f * cellsPerPixel;
        float leftX = viewCenterX - halfW;
        float rightX = viewCenterX + halfW;
        float topServerY = viewCenterY - halfH;
        float bottomServerY = viewCenterY + halfH;

        if (playerX + 1f < leftX || playerX > rightX ||
            playerY + 1f < topServerY || playerY > bottomServerY)
        {
            UIState.SetHidden(_playerMarker, true);
            return;
        }

        UIState.SetHidden(_playerMarker, false);

        // The map RenderTexture is capped (MapViewportBounds) and the Image scales
        // it to the panel, so texture pixels must be mapped to panel pixels.
        Image image = _image!;
        Rect imageRect = image.layout;
        float texLeft = (playerX + 0.5f - viewCenterX) / cellsPerPixel + texWidth * 0.5f;
        float texTop = (playerY + 0.5f - viewCenterY) / cellsPerPixel + texHeight * 0.5f;
        float screenX = imageRect.x + texLeft * imageRect.width / texWidth;
        float screenY = imageRect.y + texTop * imageRect.height / texHeight;

        if (Mathf.Abs(screenX - _lastMarkerLeft) > PositionWriteEpsilon ||
            Mathf.Abs(screenY - _lastMarkerTop) > PositionWriteEpsilon)
        {
            _playerMarker.style.left = screenX;
            _playerMarker.style.top = screenY;
            _lastMarkerLeft = screenX;
            _lastMarkerTop = screenY;
        }
    }

    private void ToggleMarking() => SetMarking(!IsMarking);

    private void SetMarking(bool on)
    {
        IsMarking = on;
        _markButton?.EnableInClassList("is-pressed", on);
    }

    /// <summary>Метка поставлена: режим установки выключается.</summary>
    public void MarkPlaced() => SetMarking(false);

    public void SyncMarks(IReadOnlyList<MapMark> marks) => _pins?.Sync(marks);

    public void SelectMarkPin(int id) => _pins?.SetSelected(id);

    public void SetLayers(MapLayers layers)
    {
        _buildings?.SetLayers(layers);
        _side?.SetLayers(layers);
        if (_pins != null && (_layers & MapLayers.Marks) != (layers & MapLayers.Marks))
        {
            UIState.SetHidden(_pins.Element, (layers & MapLayers.Marks) == 0);
        }

        _layers = layers;
    }

    /// <summary>Клетка под точкой указателя в координатах панели карты (координаты поля).</summary>
    public Vector2Int? CellAt(Vector2 localPoint)
    {
        if (_image == null)
        {
            return null;
        }

        return MapProjection.PanelPointToCell(
            localPoint,
            new MapProjection.MapView(_viewCenterX, _viewCenterY, _cellsPerPixel, _texWidth, _texHeight),
            _image.layout.width,
            _image.layout.height);
    }

    // Клетка под курсором: панель → пиксель текстуры карты → клетка сервера (обратное к положению метки игрока)
    private void ShowCellUnderPointer(Vector2 local)
    {
        if (_image == null || _cellsPerPixel <= 0f || _texWidth <= 0 || _texHeight <= 0 ||
            _image.layout.width <= 0f || _image.layout.height <= 0f)
        {
            return;
        }

        Vector2Int? cell = CellAt(local);
        if (cell != null)
        {
            ShowCell(cell.Value);
        }
    }

    // «×8»: сколько пикселей экрана приходится на клетку при текущем масштабе
    private void ShowScale()
    {
        if (_scale == null || _image == null || _cellsPerPixel <= 0f || _image.layout.width <= 0f)
        {
            return;
        }

        float pixelsPerCell = _image.layout.width / _texWidth / _cellsPerPixel;
        float rounded = pixelsPerCell >= 1f ? Mathf.Round(pixelsPerCell) : Mathf.Round(pixelsPerCell * 100f) / 100f;
        if (Mathf.Approximately(rounded, _shownScale))
        {
            return;
        }

        _shownScale = rounded;
        _scale.text = "×" + rounded.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void ShowCell(Vector2Int? cell)
    {
        if (_coords == null || cell == _shownCell)
        {
            return;
        }

        _shownCell = cell;
        _coords.text = cell is Vector2Int c ? $"{c.x}:{c.y}" : string.Empty;
        _coords.EnableInClassList("is-empty", cell == null);
    }

    public void HidePlayerMarker()
    {
        if (_playerMarker != null)
        {
            UIState.SetHidden(_playerMarker, true);
        }
    }

    public void Dispose()
    {
        _menu?.Close();
        _side?.Dispose();
        _side = null;
        _pins?.Dispose();
        _pins = null;

        if (_image != null && _geometryCallback != null)
        {
            _image.UnregisterCallback(_geometryCallback);
            _geometryCallback = null;
        }

        if (_document?.rootVisualElement != null && _wheelCallback != null)
        {
            _document.rootVisualElement.UnregisterCallback(
                _wheelCallback,
                TrickleDown.TrickleDown);
        }

        if (_image != null && _pointerMoveCallback != null && _pointerLeaveCallback != null)
        {
            _image.UnregisterCallback(_pointerMoveCallback);
            _image.UnregisterCallback(_pointerLeaveCallback);
        }

        if (_closeButton != null)
        {
            _closeButton.clicked -= _closeRequested;
        }

        if (_followButton != null)
        {
            _followButton.clicked -= _followPlayer;
        }

        if (_markButton != null)
        {
            _markButton.clicked -= ToggleMarking;
        }

        if (_zoomInButton != null)
        {
            _zoomInButton.clicked -= _zoomIn;
        }

        if (_zoomOutButton != null)
        {
            _zoomOutButton.clicked -= _zoomOut;
        }

        _grid?.Element.RemoveFromHierarchy();
        _grid = null;
        _buildings?.Element.RemoveFromHierarchy();
        _buildings = null;
        _pathOverlay?.RemoveFromHierarchy();
        _pathOverlay = null;
    }

    private void ReportBindingFailure(string message)
    {
        if (_bindingFailureReported)
        {
            return;
        }

        _bindingFailureReported = true;
        Debug.LogError(message);
    }
}
