#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.World;
using MinesServer.Data;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace Kern.UI.Map
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Kern.UI", sourceAssembly: null, sourceClassName: "WorldMapRenderer")]
    public class WorldMapRenderer : MonoBehaviour
    {
        [Header("Rendering")]
        [SerializeField]
        private float _dragSpeed = 1f;

        private readonly WorldMapPanel _panel = new();
        private readonly MapTextureController _textureController = new();
        [Inject]
        private MapCellSampler _cellSampler = null!;
        private readonly MapInteractionController _interaction = new();
        private WorldMapPointerBinder _pointerBinder = null!;
        private WorldMapInputDispatcher _inputDispatcher = null!;
        private readonly MapViewportRenderer _viewportRenderer = new();
        private readonly WorldMapMipSource _mipSource = new();
        private WorldMapLayerBinding _layerBinding = null!;
        private WorldMapRenderCoordinator _renderCoordinator = null!;
        private MapPlayerTracker _playerTracker = null!;
        private VisualElement? _documentRoot;

        private float _viewCenterX;
        private float _viewCenterY;
        private float _cellsPerPixel = 1f;
        private float _maxCellsPerPixel = 10f;

        // Remaining click route drawn over the map (transparent overlay texture).
        private readonly WorldMapPathOverlay _pathOverlay = new();
        private IClickPathWalker? _pathWalker;

        [Inject]
        private IWorldDataStorage _storage = null!;
        // Путь кэша карты есть только у самого хранилища, не у его интерфейса: файл-спутник меток кладётся рядом
        [Inject]
        private MapStorage _mapStorage = null!;
        [Inject]
        private MapManager _manager = null!;
        [Inject]
        private UIDocument _injectedDocument = null!;
        [Inject]
        private ILocalPlayerState _localPlayer = null!;

        private bool _renderRequested;
        private bool _followPlayer = true;
        private readonly WorldMapBounds _bounds = new();
        private bool _isInitialized;

        [Inject]
        private MapModeState _mapModeState = null!;

        // Места на карте: метки игрока (файл-спутник кэша), известные здания, локаль подписей
        [Inject]
        private ILocalizationService _loc = null!;
        [Inject]
        private IKnownBuildingsReader _knownBuildings = null!;
        [Inject]
        private IKnownBuildingsChanges _knownBuildingsChanges = null!;
        [Inject]
        private IItemPlacementState _placementState = null!;
        [Inject]
        private Kern.UI.Input.UIInputManager _uiInput = null!;

        // Метки и слои общие с миникартой; файл-спутник ведает эта карта
        [Inject]
        private MapPlacesState _places = null!;
        private MapMarksFile? _marksFile;
        private bool _placesAttached;
        // Снимок известных зданий устарел (пришёл пакет, снятие, сброс на WorldInit)
        private bool _buildingsDirty;

        public event Action? CloseRequested;

        protected void Start()
        {
            _documentRoot = _injectedDocument.rootVisualElement;
            if (_documentRoot.panel == null)
            {
                _documentRoot.RegisterCallback<AttachToPanelEvent>(OnDocumentAttached);
            }

            _mipSource.SetRequestRenderCallback(RequestRender);
            _pointerBinder = new WorldMapPointerBinder(_panel);
            _inputDispatcher = new WorldMapInputDispatcher(
                _interaction, _panel, _textureController, ClampViewCenter, RequestRender);
            _layerBinding = new WorldMapLayerBinding(
                _cellSampler,
                _mipSource,
                RequestRender);
            _renderCoordinator = new WorldMapRenderCoordinator(
                _panel,
                _viewportRenderer,
                _textureController,
                _mipSource,
                _layerBinding,
                _bounds,
                _cellSampler,
                _pathOverlay,
                ResetWorldViewState);
            _playerTracker = new MapPlayerTracker(_localPlayer);
            _playerTracker.OnPlayerSpawned += () =>
            {
                BindPathWalker(_localPlayer.Current as IClickPathWalker);
                _renderRequested = true;
            };
            _playerTracker.OnPlayerMoved += pos =>
            {
                if (_followPlayer)
                {
                    _viewCenterX = pos.x;
                    _viewCenterY = pos.y;
                    _renderRequested = true;
                }
            };
            _playerTracker.OnPlayerRelocated += pos =>
            {
                BindPathWalker(_localPlayer.Current as IClickPathWalker);
                if (_followPlayer)
                {
                    _viewCenterX = pos.x;
                    _viewCenterY = pos.y;
                    WorldMapViewportReset.Clamp(
                        _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                        _textureController.TexWidth, _textureController.TexHeight);
                    _renderRequested = true;
                }
            };
            _playerTracker.OnBlinkFlipped += UpdatePlayerMarker;

            TryInitialize();
            _manager.OnWorldInitialized += OnWorldReady;
        }

        private bool IsWorldReady() =>
            _manager.IsWorldInitialized && _storage.IsReady;

        private void OnWorldReady()
        {
            if (!IsWorldReady())
            {
                return;
            }

            if (!_isInitialized)
            {
                TryInitialize();
            }
            else if (_storage != null)
            {
                ResetWorldViewState(_storage);
                // Смена мира без перезагрузки сцены: у нового мира свой файл-спутник с метками.
                AttachPlaces();
            }
        }

        protected void OnEnable()
        {
            if (_isInitialized)
            {
                RebindRuntimeSources();
            }
        }

        private void TryInitialize()
        {
            if (_isInitialized || !IsWorldReady())
            {
                return;
            }

            if (!TryBindUI())
            {
                return;
            }

            _pointerBinder.Bind(OnMapPointerDown, OnMapPointerMove, OnMapPointerUp, OnMapPointerCancel, OnMapClick);
            _inputDispatcher.SetMarkPlacement(OnMarkPlacementRequested);
            _inputDispatcher.SetContextMenu(OnMapContextMenu);

            BindPathWalker(_localPlayer.Current as IClickPathWalker);

            _playerTracker ??= new MapPlayerTracker(_localPlayer);
            _playerTracker.EnsureBinding();

            InitTexture();
            ResetWorldViewState(_storage);
            AttachPlaces();

            _isInitialized = true;
            RebindRuntimeSources();

            if (_mapModeState != null && _mapModeState.IsOpen)
            {
                Show();
            }
            else
            {
                Hide();
            }
        }

        private bool TryBindUI()
        {
            // The panel may not be ready on the first attempt; it retries on demand.
            return _panel.TryBind(
                _injectedDocument,
                OnCloseButtonClicked,
                FollowPlayer,
                () => ZoomStep(-ZoomButtonStep),
                () => ZoomStep(ZoomButtonStep),
                OnWorldMapWheel,
                OnPanelGeometryChanged);
        }

        private void OnPanelGeometryChanged()
        {
            if (!_isInitialized || !enabled)
            {
                return;
            }

            if (_panel.Image != null && _textureController.CheckPanelResize(_panel.Image))
            {
                InitTexture();
                _maxCellsPerPixel = _bounds.ComputeMaxZoomOut(
                    _textureController.TexWidth,
                    _textureController.TexHeight);
                _cellsPerPixel = Mathf.Min(_cellsPerPixel, _maxCellsPerPixel);
                WorldMapViewportReset.Clamp(
                        _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                        _textureController.TexWidth, _textureController.TexHeight);
                _renderRequested = true;
            }

            UpdatePlayerMarker();
        }

        private void BindPathWalker(IClickPathWalker? walker)
        {
            if (ReferenceEquals(_pathWalker, walker))
            {
                return;
            }

            UnbindPathWalker();

            if (walker != null)
            {
                _pathWalker = walker;
                walker.OnPathChanged += OnWalkerPathChanged;
            }
        }

        private void UnbindPathWalker()
        {
            if (_pathWalker != null)
            {
                _pathWalker.OnPathChanged -= OnWalkerPathChanged;
                _pathWalker = null;
            }
        }

        private void OnDocumentAttached(AttachToPanelEvent _)
        {
            if (_documentRoot?.panel == null)
            {
                return;
            }

            _documentRoot.UnregisterCallback<AttachToPanelEvent>(OnDocumentAttached);
            OnWorldReady();
        }

        private void OnCloseButtonClicked() => CloseRequested?.Invoke();

        private void FollowPlayer()
        {
            if (_playerTracker.CurrentPlayer is not { HasServerPosition: true } player)
            {
                return;
            }

            _followPlayer = true;
            _viewCenterX = player.Position.x;
            _viewCenterY = player.Position.y;
            WorldMapViewportReset.Clamp(
                        _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                        _textureController.TexWidth, _textureController.TexHeight);
            _renderRequested = true;
        }

        private void RequestRender() => _renderRequested = true;

        // Кнопки «±» карты (макет: .map-tools) — шаг колеса от центра карты
        private const float ZoomButtonStep = 3f;

        private void ZoomStep(float delta) =>
            _inputDispatcher.HandleZoomStep(delta, _maxCellsPerPixel, ref _cellsPerPixel, ref _viewCenterX, ref _viewCenterY);

        private void OnWorldMapWheel(WheelEvent evt) =>
            _inputDispatcher.HandleWheel(evt, _maxCellsPerPixel, ref _cellsPerPixel, ref _viewCenterX, ref _viewCenterY);

        /// <summary>Закрывает контекстное меню карты, если открыто. True — Esc потрачен на меню.</summary>
        public bool CloseContextMenu() => _panel.CloseContextMenu();

        private void OnMapClick(ClickEvent evt) =>
            _inputDispatcher.HandleClick(
                evt,
                _viewCenterX,
                _viewCenterY,
                _cellsPerPixel,
                _localPlayer.Current as IClickPathWalker);

        // ── Места на карте: метки, известные здания, слои ─────────────────────────────

        // Привязывает места к кэшу мира, а при смене мира — перевязывает к новому файлу-спутнику.
        // Кэш открывается после WorldInit, поэтому вызов повторяется из Update и Show.
        private void AttachPlaces()
        {
            if (_panel.Overlay == null || string.IsNullOrEmpty(_mapStorage.MapFilePath))
            {
                return;
            }

            if (_placesAttached)
            {
                if (_marksFile!.BelongsTo(_mapStorage.MapFilePath))
                {
                    return;
                }

                // Другой мир: метки перечитываются. Load поднимает Changed — записывать нечего,
                // обработчик на время чтения снят; пины обновляются здесь же.
                _places.Marks.Changed -= OnMarksChanged;
                LoadPlaces(_mapStorage.MapFilePath);
                _places.Marks.Changed += OnMarksChanged;
                _panel.SetLayers(_places.Layers);
                _panel.SyncMarks(_places.Marks.Marks);
                return;
            }

            LoadPlaces(_mapStorage.MapFilePath);
            _panel.AttachPlaces(
                _uiInput, _loc, _places.Marks, _knownBuildings, _knownBuildingsChanges, OnMarkPinClicked);
            _places.Marks.Changed += OnMarksChanged;
            _knownBuildingsChanges.Changed += OnKnownBuildingsChanged;
            if (_panel.Side != null)
            {
                _panel.Side.LayerToggled += OnLayerToggled;
                _panel.Side.PlaceActivated += OnPlaceActivated;
            }

            _panel.SetLayers(_places.Layers);
            _panel.SyncMarks(_places.Marks.Marks);
            ApplyKnownBuildings();
            _placesAttached = true;
        }

        private void LoadPlaces(string mapFilePath)
        {
            _marksFile = new MapMarksFile(mapFilePath);
            MapPlacesSave save = _marksFile.Load();
            _places.Marks.Load(save.Marks, _loc.Get("hud.map.mark_default_name"));
            _places.SetLayers((MapLayers)save.Layers);
        }

        private void DetachPlaces()
        {
            if (!_placesAttached)
            {
                return;
            }

            _placesAttached = false;
            _places.Marks.Changed -= OnMarksChanged;
            _knownBuildingsChanges.Changed -= OnKnownBuildingsChanged;
            if (_panel.Side != null)
            {
                _panel.Side.LayerToggled -= OnLayerToggled;
                _panel.Side.PlaceActivated -= OnPlaceActivated;
            }
        }

        private void OnMarksChanged()
        {
            _panel.SyncMarks(_places.Marks.Marks);
            SavePlaces();
        }

        private void OnKnownBuildingsChanged() => _buildingsDirty = true;

        // Пакеты зданий приходят пачками: слой перестраивается один раз за кадр, а не на пакет.
        // Снимок — копия: Snapshot() отдаёт живое представление словаря BuildingManager.
        private void ApplyKnownBuildings()
        {
            _buildingsDirty = false;
            _panel.Buildings?.SetPlacements(_placementState);
            _panel.Buildings?.SetBuildings(new List<KnownBuilding>(_knownBuildings.Snapshot()));
        }

        private void SavePlaces()
        {
            if (_marksFile == null)
            {
                return;
            }

            try
            {
                var save = new MapPlacesSave { Layers = (int)_places.Layers };
                save.Marks.AddRange(_places.Marks.Marks);
                _marksFile.Save(save);
            }
            catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning($"[WorldMap] Could not save places: {exception.Message}");
            }
        }

        private void OnMarkPlacementRequested(Vector2Int cell)
        {
            try
            {
                MapMark mark = _places.Marks.Add(
                    cell.x, cell.y, string.Empty, NextColor(), _places.Marks.NextDefaultName(_loc.Get("hud.map.mark_default_name")));
                _panel.MarkPlaced();
                SelectMark(mark.Id);
            }
            catch (InvalidOperationException exception)
            {
                _panel.MarkPlaced();
                _panel.ShowNotice(_loc.Get("hud.map.mark_limit", MapMarks.MaxMarks), Time.unscaledTime);
                UnityEngine.Debug.Log($"[WorldMap] {exception.Message}");
            }
        }

        // Цвет новой метки — следующий за цветом последней: соседние метки различаются.
        private byte NextColor()
        {
            IReadOnlyList<MapMark> marks = _places.Marks.Marks;
            return marks.Count == 0 ? (byte)0 : (byte)((marks[^1].ColorIndex + 1) % MapMarks.PaletteSize);
        }

        private void OnMarkPinClicked(MapMark mark) => SelectMark(mark.Id);

        private void SelectMark(int id)
        {
            _panel.Side?.SelectMark(id);
            _panel.SelectMarkPin(id);
        }

        private void OnLayerToggled(MapLayers layer, bool on)
        {
            _places.SetLayers(on ? _places.Layers | layer : _places.Layers & ~layer);
            _panel.SetLayers(_places.Layers);
            SavePlaces();
        }

        // Клик по строке «Места» или клавише «Показать»: центр на клетку; при крупном
        // отдалении — приблизить до читаемого (макет js/map.js: zi < 4 → 4).
        private void OnPlaceActivated(Vector2Int cell)
        {
            _followPlayer = false;
            _viewCenterX = cell.x;
            _viewCenterY = cell.y;
            const float readableCellsPerPixel = 2f;
            if (_cellsPerPixel > readableCellsPerPixel)
            {
                _cellsPerPixel = readableCellsPerPixel;
            }

            WorldMapViewportReset.Clamp(
                _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                _textureController.TexWidth, _textureController.TexHeight);
            _renderRequested = true;
        }

        private void OnMapContextMenu(Vector2 anchor, Vector2Int cell)
        {
            _panel.OpenContextMenu(
                anchor,
                cell,
                _loc.Get("hud.map.menu_copy"),
                _loc.Get("hud.map.menu_mark"),
                CopyCoordinates,
                OnMarkPlacementRequested);
        }

        private void CopyCoordinates(Vector2Int cell)
        {
            GUIUtility.systemCopyBuffer = cell.x + ":" + cell.y;
            _panel.ShowNotice(
                string.Format(System.Globalization.CultureInfo.InvariantCulture, _loc.Get("hud.map.copied"), cell.x + ":" + cell.y),
                Time.unscaledTime);
        }

        private void OnMapPointerDown(PointerDownEvent evt) =>
            _inputDispatcher.HandlePointerDown(evt);

        private void OnMapPointerMove(PointerMoveEvent evt) =>
            _inputDispatcher.HandlePointerMove(evt, _maxCellsPerPixel, ref _cellsPerPixel, _dragSpeed, ref _viewCenterX, ref _viewCenterY, ref _followPlayer);

        private void OnMapPointerUp(PointerUpEvent evt) =>
            _inputDispatcher.HandlePointerUp(evt);

        private void OnMapPointerCancel(PointerCancelEvent evt) => _inputDispatcher.Reset();

        private void ResetWorldViewState(IWorldDataStorage storage) => WorldMapViewportReset.Apply(
            _bounds,
            _manager,
            _viewportRenderer,
            _layerBinding,
            storage,
            _textureController,
            _playerTracker,
            ref _cellsPerPixel,
            ref _maxCellsPerPixel,
            ref _viewCenterX,
            ref _viewCenterY,
            ref _renderRequested);

        protected void OnDestroy()
        {
            if (_documentRoot != null)
            {
                _documentRoot.UnregisterCallback<AttachToPanelEvent>(OnDocumentAttached);
            }

            _pointerBinder?.Dispose();

            UnbindPathWalker();
            _pathOverlay.Dispose();

            DetachPlaces();
            _panel.Dispose();
            _textureController.DestroyTexture();
            _viewportRenderer.Dispose();

            _manager.OnWorldInitialized -= OnWorldReady;

            _playerTracker?.Dispose();

            _layerBinding?.Dispose();
            _mipSource.Dispose();
        }

        private void RebindRuntimeSources()
        {
            if (_storage == null)
            {
                return;
            }

            MapManager manager = _manager ?? throw new InvalidOperationException(
                "WorldMapRenderer cannot rebind runtime sources before MapManager injection.");

            _playerTracker?.EnsureBinding();
            BindPathWalker(_localPlayer?.Current as IClickPathWalker);
            _layerBinding.BindStorage(_storage);

            if (_storage.CellLayer == null)
            {
                _layerBinding.BindCellLayer(null);
                return;
            }

            IWorldLayer<CellType> cellLayer = _storage.CellLayer;
            if (_layerBinding.BindCellLayer(cellLayer))
            {
                _layerBinding.BindMipScan(manager.WorldWidth, manager.WorldHeight, _viewportRenderer.CellColorTable);
                return;
            }

            _layerBinding.RebindCellEvents();
        }

        protected void Update()
        {
            if (!enabled || !_isInitialized)
            {
                return;
            }

            if (_panel.IsDocumentDisabled)
            {
                return;
            }

            if (_manager == null || _storage == null ||
                !_manager.IsWorldInitialized || !_storage.IsReady)
            {
                _layerBinding.BindCellLayer(null);
                _renderRequested = false;
                return;
            }

            if (_panel.Image != null && _textureController.CheckPanelResize(_panel.Image))
            {
                InitTexture();
                _maxCellsPerPixel = _bounds.ComputeMaxZoomOut(
                    _textureController.TexWidth,
                    _textureController.TexHeight);
                _cellsPerPixel = Mathf.Min(_cellsPerPixel, _maxCellsPerPixel);
                WorldMapViewportReset.Clamp(
                        _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                        _textureController.TexWidth, _textureController.TexHeight);
                _renderRequested = true;
            }

            _playerTracker.Update(
                Time.deltaTime,
                _followPlayer,
                ref _viewCenterX,
                ref _viewCenterY,
                ref _renderRequested);

            _mipSource.ApplyPending();

            // Кэш мира открывается после WorldInit: места привязываются, когда файл появился.
            AttachPlaces();

            if (_buildingsDirty)
            {
                ApplyKnownBuildings();
            }

            _panel.TickNotice(Time.unscaledTime);

            UpdatePlayerMarker();

            HandleQueuedRender();
        }

        public void Show()
        {
            if (!_isInitialized)
            {
                TryInitialize();
                if (!_isInitialized)
                {
                    return;
                }
            }

            if (_storage == null || _manager == null || _panel.Overlay == null)
            {
                return;
            }

            // Слои и список мест актуальны до первого кадра окна
            AttachPlaces();
            if (_buildingsDirty)
            {
                ApplyKnownBuildings();
            }

            _panel.Show();

            enabled = true;
            _renderRequested = true;
            _followPlayer = true;
            _playerTracker?.ResetState();
            UpdatePlayerMarker();
        }

        public void Hide()
        {
            _inputDispatcher.Reset();
            _panel.HidePlayerMarker();
            _panel.Hide();
            enabled = false;
        }

        public void SetViewCenter(float worldX, float worldY)
        {
            if (!Mathf.Approximately(_viewCenterX, worldX) ||
                !Mathf.Approximately(_viewCenterY, worldY))
            {
                _renderRequested = true;
            }

            _viewCenterX = worldX;
            _viewCenterY = worldY;
            WorldMapViewportReset.Clamp(
                        _bounds, ref _viewCenterX, ref _viewCenterY, _cellsPerPixel,
                        _textureController.TexWidth, _textureController.TexHeight);
        }

        private void InitTexture()
        {
            Image viewport = _panel.Image ?? throw new InvalidOperationException(
                "[WorldMapRenderer] UI must be bound before the map texture.");
            _viewportRenderer.InvalidateViewState();
            _textureController.InitTexture(viewport, viewport);
            _pathOverlay.Ensure(_panel, _textureController.TexWidth, _textureController.TexHeight);
        }

        private void OnWalkerPathChanged(IReadOnlyList<Vector2Int>? _) => _renderRequested = true;

        private void HandleQueuedRender() => _renderCoordinator.Render(
            _storage,
            _manager,
            _pathWalker,
            _playerTracker?.CurrentPlayer,
            _cellsPerPixel,
            _viewCenterX,
            _viewCenterY,
            ref _renderRequested);

        private void ClampViewCenter()
        {
            if (_manager == null)
            {
                return;
            }

            _bounds.Clamp(
                ref _viewCenterX,
                ref _viewCenterY,
                _cellsPerPixel,
                _textureController.TexWidth,
                _textureController.TexHeight);
        }

        private void UpdatePlayerMarker() => _panel.UpdatePlayerMarker(
            _playerTracker?.CurrentPlayer,
            _viewCenterX,
            _viewCenterY,
            _cellsPerPixel,
            _textureController.TexWidth,
            _textureController.TexHeight,
            _playerTracker?.PlayerBlinkState ?? false);


    }
}
