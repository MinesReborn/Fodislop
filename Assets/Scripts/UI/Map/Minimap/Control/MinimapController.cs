#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.World;
using MinesServer.Data;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace Kern.UI.Map
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Kern.UI", sourceAssembly: null, sourceClassName: "MinimapController")]
    public class MinimapController : MonoBehaviour
    {
        // Миникарта макета (visual/kern-ui .minimap): поле 262 px, клетка — 2 px. Текстура — клетка на пиксель,
        // панель растягивает её ровно вдвое: точечная выборка без неровных пикселей
        private const int UiSize = 131;

        [Inject]
        private UIDocument _doc = null!;
        [Inject]
        private MapModeState _mapModeState = null!;
        [Inject]
        private IInputBlocker _inputBlocker = null!;
        [Inject]
        private ILocalPlayerState _localPlayer = null!;
        [Inject]
        private IWorldPresentationState _presentationState = null!;
        private MinimapUIController? _ui;
        private RenderTexture? _minimapTexture;

        // Привязка к игроку создаётся при первом обращении: GameLifetimeScope
        // включает сервисы сцены после инъекции, и OnEnable приходит раньше Start.
        private MinimapPlayerBinding? _playerBindingInstance;

        private MinimapPlayerBinding PlayerBinding => _playerBindingInstance ??=
            new MinimapPlayerBinding(_localPlayer, OnPlayerChanged, OnPlayerMoved, OnWalkerPathChanged);
        [Inject]
        private MapStorage _mapStorage = null!;

        [Inject]
        private MapManager _mapManager = null!;

        // Места на миникарте: свои метки и известные здания — точками поверх клеток
        [Inject]
        private MapPlacesState _places = null!;
        [Inject]
        private IKnownBuildingsReader _knownBuildings = null!;
        [Inject]
        private IKnownBuildingsChanges _knownBuildingsChanges = null!;
        private bool _knownBuildingsDirty;
        private IWorldLayer<CellType>? _cellLayer;
        private int _worldWidth;
        private int _worldHeight;

        private MinimapTextureRenderer? _textureRenderer;
        private readonly MapCellSampler _cellSampler = new();
        private MinimapCellInvalidation _cellInvalidation = null!;
        private readonly MinimapRefreshPolicy _refreshPolicy = new();
        private readonly MinimapRefreshLoop _refreshLoop = new();
        private Action _reinitializeWorldState = null!;
        private Func<int, int, bool, bool> _refreshTexture = null!;
        private Action<bool> _setVisible = null!;
        private bool _ready;
        private bool _lastRefreshHadLoadedCells;
        private IWorldLayer<CellType>? _subscribedCellLayer;

        // Остаток клик-маршрута для отрисовки нитью на миникарте (null - нет).

        protected void Start()
        {
            _reinitializeWorldState = ReinitializeWorldState;
            _refreshTexture = RefreshTexture;
            _setVisible = SetVisible;
            _cellInvalidation = new MinimapCellInvalidation(_cellSampler);
            _textureRenderer = new MinimapTextureRenderer(UiSize);

            // Палитра пишется compute-шейдером уже в linear; ReadWrite.Default
            // в Linear-проекте дал бы RT sRGB-флаг — decode при выборке темнил
            // бы карту, и по-разному на Metal и D3D11.
            _minimapTexture = new RenderTexture(UiSize, UiSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "MinimapRenderTexture",
                enableRandomWrite = true,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _minimapTexture.Create();

            _ui = new MinimapUIController(_doc, _minimapTexture, _textureRenderer.PathOverlay, RequestMinimapMove);
            _ui.TryCreate();
            _mapModeState.Changed += OnMapModeChanged;
            _presentationState.Changed += OnPresentationStateChanged;
            PlayerBinding.Subscribe();
            _mapStorage.CellChanged += OnCellChanged;
            _mapStorage.RegionChanged += OnRegionChanged;
            _places.Marks.Changed += OnPlacesChanged;
            _places.LayersChanged += OnPlacesChanged;
            _knownBuildingsChanges.Changed += OnKnownBuildingsChanged;

            if (_mapManager != null)
            {
                _mapManager.OnWorldInitialized += OnWorldReady;
                _mapManager.OnWorldDataLoaded += OnWorldReady;
            }
            if (IsWorldReady())
            {
                OnWorldReady();
            }

            PlayerBinding.BindPlayer(_localPlayer.Current);

            OnPresentationStateChanged(_presentationState.Current);
        }
        private bool IsWorldReady() =>
            _mapManager != null && _mapManager.IsWorldInitialized &&
            _mapStorage != null && _mapStorage.IsReady;

        private void OnWorldReady()
        {
            if (!IsWorldReady())
            {
                return;
            }

            if (!_ready)
            {
                TryInitialize();
            }
            else
            {
                ReinitializeWorldState();
            }
        }
        private void OnPlayerChanged(ILocalPlayer? player)
        {
            if (player == null)
            {
                PlayerBinding.BindPlayer(null);
                return;
            }

            PlayerBinding.BindPlayer(player);

            if (_ready)
            {
                if (!_presentationState.IsStable)
                {
                    return;
                }

                _ui?.UpdateCoordinates(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                bool minimapVisible = !_mapModeState.IsOpen;
                if (minimapVisible)
                {
                    RefreshTexture(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                }

                _refreshPolicy.RecordInitialRefresh(
                    Time.time,
                    PlayerBinding.Player!.Position,
                    _mapStorage?.Revision ?? -1,
                    minimapVisible,
                    _lastRefreshHadLoadedCells);
            }
        }
        protected void Update()
        {
            _refreshLoop.Process(
                _doc,
                _ui,
                _mapModeState,
                _mapStorage,
                _cellLayer,
                PlayerBinding.Player,
                _worldWidth,
                _worldHeight,
                _ready && _presentationState.IsStable,
                _lastRefreshHadLoadedCells,
                _cellInvalidation,
                _refreshPolicy,
                _cellSampler,
                _reinitializeWorldState,
                _refreshTexture,
                _setVisible);

            // Здания приходят пачками (каждый шаг — пакеты района): без троттлинга каждый
            // пакет-кадр давал compute-диспетч, загрузку оверлей-текстуры и перерисовку UI.
            // Точки обновляет та же политика, что и клетки, — не чаще 0,1 с.
            if (_knownBuildingsDirty && _refreshPolicy.CanRefresh(Time.time))
            {
                _knownBuildingsDirty = false;
                RefreshOutsidePolicy();
            }
        }
        private void ReinitializeWorldState()
        {
            _ready = false;
            InitializeWorldState();
        }
        private void TryInitialize()
        {
            if (_localPlayer == null || _mapModeState == null)
            {
                return;
            }

            if (_mapManager == null || !_mapManager.IsWorldInitialized)
            {
                return;
            }

            if (_mapStorage == null || !_mapStorage.IsReady)
            {
                return;
            }

            ILocalPlayer? localPlayer = _localPlayer.Current;
            PlayerBinding.BindPlayer(localPlayer);

            if (!_ready)
            {
                InitializeWorldState();
            }

            if (PlayerBinding.Player != null && PlayerBinding.Player!.HasServerPosition && !_refreshPolicy.InitialRefreshDone)
            {
                _ui?.UpdateCoordinates(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                bool minimapVisible = !_mapModeState.IsOpen;
                if (minimapVisible)
                {
                    RefreshTexture(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                }

                _refreshPolicy.RecordInitialRefresh(
                    Time.time,
                    PlayerBinding.Player!.Position,
                    _mapStorage.Revision,
                    minimapVisible,
                    _lastRefreshHadLoadedCells);
            }
        }

        private void InitializeWorldState()
        {
            if (_mapModeState == null || _mapStorage == null || _mapManager == null)
            {
                return;
            }

            _cellLayer = _mapStorage.CellLayer;
            if (_cellLayer == null)
            {
                return;
            }

            if (!ReferenceEquals(_subscribedCellLayer, _cellLayer))
            {
                if (_subscribedCellLayer != null)
                {
                    _subscribedCellLayer.ChunkLoaded -= OnChunkLoaded;
                }

                _subscribedCellLayer = _cellLayer;
                _subscribedCellLayer.ChunkLoaded += OnChunkLoaded;
                _cellSampler.Bind(_cellLayer);
                _cellSampler.Invalidate();
                _refreshPolicy.InvalidateStorageRevision();
            }

            _worldWidth = _mapManager.WorldWidth;
            _worldHeight = _mapManager.WorldHeight;
            _textureRenderer?.CacheCellColors(_mapManager);
            _ready = true;
            RefreshTexture(_worldWidth / 2, _worldHeight / 2, drawPlayerMarker: false);
            SetVisible(!_mapModeState.IsOpen);
        }

        // Клик по блоку миникарты: пиксель текстуры -> серверная клетка
        // относительно центра (робота) -> клик-маршрут, та же логика, что
        // у ЛКМ по миру (PlayerInteractionController.HandleMouseClick).
        private void RequestMinimapMove(int texX, int texY)
        {
            if (_inputBlocker.IsInputBlockedExcludingMapMode)
            {
                return;
            }

            if (PlayerBinding.Player is not { HasServerPosition: true } player)
            {
                return;
            }

            if (_textureRenderer == null)
            {
                return;
            }

            Vector2Int server = _textureRenderer.PixelToServerCell(
                texX,
                texY,
                player.Position.x,
                player.Position.y);
            if (server.x < 0 || server.y < 0 ||
                server.x >= _worldWidth || server.y >= _worldHeight)
            {
                return;
            }

            (_localPlayer.Current as IClickPathWalker)?.TryStartPath(server);
        }

        protected void OnEnable()
        {
            if (_mapModeState == null)
            {
                return;
            }

            PlayerBinding.Subscribe();
            if (_ready)
            {
                RebindRuntimeSources();
                SetVisible(!_mapModeState.IsOpen);
            }
        }

        protected void OnDisable()
        {
            _playerBindingInstance?.Unsubscribe();
            SetVisible(false);
        }

        private void RebindRuntimeSources()
        {
            if (_mapManager == null || _mapStorage == null)
            {
                _ready = false;
                return;
            }

            if (_localPlayer == null)
            {
                _ready = false;
                return;
            }

            PlayerBinding.Unsubscribe();
            PlayerBinding.BindPlayer(_localPlayer.Current);

            PlayerBinding.Subscribe();

            if (_subscribedCellLayer != null)
            {
                _subscribedCellLayer.ChunkLoaded -= OnChunkLoaded;
                _subscribedCellLayer = null;
            }

            _cellLayer = null;
            _cellSampler.Bind(null);
            _cellSampler.Invalidate();
            _refreshPolicy.Reset();
            _ready = false;
            InitializeWorldState();
        }

        private void OnPlayerMoved(Vector2Int oldPos, Vector2Int newPos)
        {
            if (!isActiveAndEnabled || !_ready || !_presentationState.IsStable)
            {
                return;
            }

            if (PlayerBinding.Player != null)
            {
                _ui?.UpdateCoordinates(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
            }

            if (_mapModeState.IsOpen)
            {
                return;
            }

            long movedCells = Math.Abs((long)newPos.x - oldPos.x) +
                Math.Abs((long)newPos.y - oldPos.y);
            if (movedCells > 1)
            {
                _cellSampler.Invalidate();
                RefreshTexture(newPos.x, newPos.y);
                MapStorage storage = _mapStorage ??
                    throw new InvalidOperationException("Minimap storage was lost during relocation.");
                _refreshPolicy.RecordRefresh(Time.time, storage.Revision, _lastRefreshHadLoadedCells);
                return;
            }

            _refreshPolicy.NotifyPlayerMoved(newPos, Time.time, out bool shouldRefreshNow);
            if (shouldRefreshNow)
            {
                RefreshTexture(newPos.x, newPos.y);
                MapStorage storage = _mapStorage ??
                    throw new InvalidOperationException("Minimap storage was lost during refresh.");
                _refreshPolicy.RecordRefresh(Time.time, storage.Revision, _lastRefreshHadLoadedCells);
            }
        }

        private void OnChunkLoaded(int serverX, int serverY, int width, int height)
        {
            _cellInvalidation.OnChunkLoaded(serverX, serverY);
            _refreshPolicy.NotifyChunkLoaded();
        }

        private void OnCellChanged(int serverX, int serverY)
        {
            _cellInvalidation.OnCellChanged(serverX, serverY);
        }

        private void OnRegionChanged(int startX, int startY, int width, int height)
        {
            _cellInvalidation.OnRegionChanged(startX, startY, width, height, _cellLayer);
        }

        // Маршрут стартовал или снят, метка поставлена, перекрашена или снята, слой выключен:
        // мгновенная перерисовка миникарты, чтобы нить пути и точки появились/исчезли
        // без ожидания троттлинга политики.
        private void OnWalkerPathChanged(IReadOnlyList<Vector2Int>? _) => RefreshOutsidePolicy();

        private void OnPlacesChanged() => RefreshOutsidePolicy();

        private void OnKnownBuildingsChanged() => _knownBuildingsDirty = true;

        private void RefreshOutsidePolicy()
        {
            if (!isActiveAndEnabled || !_ready || !_presentationState.IsStable || _mapModeState.IsOpen)
            {
                return;
            }

            if (PlayerBinding.Player is { HasServerPosition: true } player)
            {
                RefreshTexture(player.Position.x, player.Position.y);
                _refreshPolicy.RecordRefresh(Time.time, _mapStorage?.Revision ?? -1, _lastRefreshHadLoadedCells);
            }
        }

        // Слой меток или зданий выключен в «Показывать» — на миникарте его точек тоже нет.
        private bool RefreshTexture(int playerX, int playerY, bool drawPlayerMarker = true) =>
            _textureRenderer != null && _presentationState != null
                ? _textureRenderer.TryRender(
                    _minimapTexture,
                    _presentationState.IsStable,
                    playerX,
                    playerY,
                    _worldWidth,
                    _worldHeight,
                    _cellSampler,
                    PlayerBinding.PathWalker,
                    PlayerBinding.ClickPath,
                    _places.IsVisible(MapLayers.Marks) ? _places.Marks.Marks : null,
                    _places.IsVisible(MapLayers.Buildings) ? _knownBuildings.Snapshot() : null,
                    _ui is null ? null : _ui.MarkDirty,
                    drawPlayerMarker)
                : false;

        protected void OnDestroy()
        {
            if (_mapModeState != null)
            {
                _mapModeState.Changed -= OnMapModeChanged;
            }

            if (_presentationState != null)
            {
                _presentationState.Changed -= OnPresentationStateChanged;
            }

            if (_places != null)
            {
                _places.Marks.Changed -= OnPlacesChanged;
                _places.LayersChanged -= OnPlacesChanged;
            }

            if (_knownBuildingsChanges != null)
            {
                _knownBuildingsChanges.Changed -= OnKnownBuildingsChanged;
            }

            _playerBindingInstance?.Unsubscribe();

            if (_mapStorage != null)
            {
                _mapStorage.CellChanged -= OnCellChanged;
                _mapStorage.RegionChanged -= OnRegionChanged;
            }

            if (_mapManager != null)
            {
                _mapManager.OnWorldInitialized -= OnWorldReady;
                _mapManager.OnWorldDataLoaded -= OnWorldReady;
            }

            if (_subscribedCellLayer != null)
            {
                _subscribedCellLayer.ChunkLoaded -= OnChunkLoaded;
                _subscribedCellLayer = null;
            }

            _textureRenderer?.Dispose();
            _ui?.Dispose();
            _ui = null;

            _playerBindingInstance?.Dispose();

            if (_minimapTexture != null)
            {
                if (_minimapTexture.IsCreated())
                {
                    _minimapTexture.Release();
                }

                Destroy(_minimapTexture);
                _minimapTexture = null;
            }
        }

        private void SetVisible(bool visible) =>
            _ui?.SetVisible(visible && (_presentationState.IsStable || _presentationState.HasPublishedView));

        private void OnPresentationStateChanged(WorldPresentationSnapshot snapshot)
        {
            if (snapshot.Phase != WorldPresentationPhase.Stable)
            {
                SetVisible(_presentationState.HasPublishedView && !_mapModeState.IsOpen);
                return;
            }

            if (_ready && PlayerBinding.Player is { HasServerPosition: true })
            {
                _ui?.UpdateCoordinates(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                RefreshTexture(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                _refreshPolicy.RecordRefresh(
                    Time.time,
                    _mapStorage.Revision,
                    _lastRefreshHadLoadedCells);
            }

            SetVisible(!_mapModeState.IsOpen);
        }

        private void OnMapModeChanged(bool mapModeEnabled)
        {
            SetVisible(!mapModeEnabled);
            if (_presentationState.IsStable &&
                !mapModeEnabled && _ready && PlayerBinding.Player is { HasServerPosition: true })
            {
                RefreshTexture(PlayerBinding.Player!.Position.x, PlayerBinding.Player!.Position.y);
                _refreshPolicy.RecordRefresh(Time.time, _mapStorage.Revision, _lastRefreshHadLoadedCells);
            }
        }
    }
}
