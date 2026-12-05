#nullable enable

using Kern.Core.Interfaces.Diagnostics;
using Kern.Core.Interfaces.WorldLighting;
using System;
using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Lifecycle;
using MinesServer.Data;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using VContainer;

using Kern.Diagnostics.Memory;

using Kern.Diagnostics.World;
using Kern.World.Streaming;

namespace Kern.World.Terrain
{
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [DefaultExecutionOrder(100)]
    public class TerrainRenderer : MonoBehaviour, Kern.Core.Interfaces.WorldLighting.ILightingGeometryContributor
    {
        [Header("Configuration")]
        [SerializeField]
        private float _cellSize = WorldGridDefaults.CellSize;
        [SerializeField]
        private Shader? _terrainShader = null;
        [SerializeField]
        private string _sortingLayerName = "Default";
        [SerializeField]
        private int _sortingOrder = WorldRenderLayers.TerrainSortingOrder;
        [SerializeField]
        private int _doorOverlaySortingOrder = 500;
        [SerializeField]
        private int _viewportPadding = 2;

        [Inject]
        private IWorldPresentationState _presentationState = null!;

        [Inject]
        private IWorldDataStorage _storage = null!;
        [Inject]
        private IConnectionService _connectionService = null!;
        [Inject]
        private MapManager _mapManager = null!;
        [Inject]
        private ITextureService _textureService = null!;
        [Inject]
        private IAssetLoader _assetLoader = null!;
        [Inject]
        private IClientConfigManager _clientConfigManager = null!;
        [Inject]
        private IFrameTelemetry _telemetry = null!;
        [Inject]
        private IRuntimeDebugSettings _debugSettings = null!;
        [Inject]
        private ITerrainLightingExchange _terrainLightingExchange = null!;
        [Inject]
        private ILocalPlayerState _localPlayer = null!;
        [Inject]
        private IGameplayCamera _gameplayCamera = null!;
        [Inject]
        private ISceneObjectFactory _sceneObjects = null!;

        private static readonly ProfilerMarker s_terrainLateUpdateMarker =
            new("Kern.Terrain.LateUpdate.CPU");

        private static readonly AllocationLedger.Entry s_allocationEntry =
            AllocationLedger.Register("Террейн — LateUpdate");

        private readonly TerrainWindow _window = new();
        private readonly TerrainFramePlanner _planner = new();
        private readonly TerrainMeshManager _meshManager = new();
        private readonly TerrainPresentationWindow _presentation = new();
        private TerrainFrameDiagnostics? _diagnostics;
        private TerrainClientConfigApplier? _configApplier;
        private TerrainWorldChangeHandler? _worldChangeHandler;

        private MeshFilter? _meshFilter;
        private MeshRenderer? _meshRenderer;
        private readonly TerrainCameraFrameState _cameraFrame = new();
        private TerrainSubscriptions? _subscriptions;

        private const float TerrainHiddenReportDelaySeconds = 0.5f;
        private const float TerrainHiddenReportIntervalSeconds = 2f;

        private RectInt _lightingViewport;
        private bool _fatalBuildError;
        private float _terrainHiddenSince = -1f;
        private float _nextTerrainHiddenLogTime;
        private TerrainLightingFramePublisher? _lightingFramePublisher;
        private readonly List<RectInt> _publishedChangedRegions = new();

        private TerrainLightingFramePublisher LightingFramePublisher =>
            _lightingFramePublisher ??= new(_terrainLightingExchange);

        public bool BypassCPUMeshRebuild
        {
            get => _debugSettings.BypassCPUMeshRebuild;
            set => _debugSettings.BypassCPUMeshRebuild = value;
        }

        public bool BypassTerrainDraw
        {
            get => _debugSettings.BypassTerrainDraw;
            set => _debugSettings.BypassTerrainDraw = value;
        }

        private ulong CommittedContentRevision => _window.PublishedContentRevision;

        ulong Kern.Core.Interfaces.WorldLighting.ILightingGeometryContributor.LightingGeometryRevision =>
            CommittedContentRevision;

        public bool HasPublishedTerrain => _window.CellsCommitted;

        private TerrainFrameDiagnostics Diagnostics => _diagnostics ??= new(_window);

        private TerrainClientConfigApplier ConfigApplier => _configApplier ??= new(_window);

        private TerrainWorldChangeHandler WorldChanges =>
            _worldChangeHandler ??= new TerrainWorldChangeHandler(
                _window,
                _telemetry,
                () => _storage,
                () => _mapManager,
                () => _textureService,
                () => _terrainShader,
                () => LightingFramePublisher);

        internal int LastFullBuildAnchoredForegroundCellCount =>
            _window.Driver.Pipeline.CellBuilder.LastFullBuildAnchoredForegroundCellCount;

        internal TerrainCellBuffers CellBuffers => _window.Driver.Pipeline.CellBuilder.Buffers;

        public bool IsReadyForGameplay =>
            TerrainReadiness.IsReadyForGameplay(_window, _textureService) &&
            LightingFramePublisher.HasValidatedLightingOutput;

        public void ApplyClientConfig() => ConfigApplier.ApplyAndRecord(_clientConfigManager, WorldChanges);

        public int SubmittedDepthCarrierQuads => _presentation.SubmittedDepthCarrierQuads;

        public void ApplyDepthConfig()
        {
            ClientConfig config = _clientConfigManager?.Config ??
                throw new InvalidOperationException("Terrain depth requires an initialized ClientConfig.");
            _window.Driver.Presentation.ApplyDepthConfig(config);
        }

        public void EnsureSubscriptions()
        {
            _subscriptions ??= new TerrainSubscriptions(
                WorldChanges.HandleCellChanged,
                WorldChanges.HandleRegionChanged,
                OnTextureLoaded,
                WorldChanges.HandleDecalAtlasLoaded,
                OnWorldDataLoaded,
                WorldChanges.HandleChunkLoaded);
            _subscriptions.Bind(_storage, _textureService, _mapManager);
        }

        public void RenderMaterialGlowFields(
            CommandBuffer commandBuffer,
            in Kern.Core.Interfaces.WorldLighting.LightingMaterialGlowContext context) =>
            _meshManager.RenderLightingMaterialFields(
                commandBuffer,
                context.MaterialField,
                context.GlowField,
                context.WorldRect,
                transform.localToWorldMatrix,
                _window.Driver.Presentation.CellMaterials,
                _window.CellIdMesh,
                _presentation.ViewOffset);

        public void RenderAmbientOcclusionField(
            CommandBuffer commandBuffer,
            in Kern.Core.Interfaces.WorldLighting.LightingAmbientOcclusionContext context) =>
            _meshManager.RenderLightingAmbientOcclusionField(
                commandBuffer,
                context.AmbientOcclusionField,
                context.WorldRect,
                transform.localToWorldMatrix,
                _window.Driver.Presentation.CellMaterials,
                _window.CellIdMesh,
                _presentation.ViewOffset,
                context.RasterRect);

        protected void Awake()
        {
            InitializeSceneBindings();
        }

        protected void Start() => _cameraFrame.SetCamera(_gameplayCamera?.Camera);

        protected void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;
            _presentation.Dispose();
            _diagnostics?.Dispose();
            _diagnostics = null;
            (_telemetry as ITerrainTextureUploadTelemetryReceiver)?.BindTerrainTextureUploadTelemetry(null);
            _window.Dispose();
        }

        protected void LateUpdate()
        {
            if (_fatalBuildError)
            {
                return;
            }

            using var terrainLateUpdateMarker = s_terrainLateUpdateMarker.Auto();
            using var allocationScope = AllocationLedger.Measure(s_allocationEntry);
            long stallStart = TerrainStallReport.Begin();
            (_telemetry as ITerrainTextureUploadTelemetryReceiver)?.BindTerrainTextureUploadTelemetry(_window.UploadTelemetry);

            _telemetry.ResetFrameTimers();
            if (_mapManager == null || _storage == null || !_storage.IsReady)
            {
                return;
            }

            if (_localPlayer?.Current is not { HasServerPosition: true } localPlayer)
            {
                return;
            }

            if (LightingFramePublisher.WorldGeneration == 0)
            {
                BeginTerrainWorldGeneration();
            }

            Diagnostics.Mark(1 << 1, "[TerrainDiag] gate passed: storage ready");
            if (!TryResolveCamera())
            {
                return;
            }

            _cameraFrame.UpdateSpeedEstimate(
                Time.unscaledDeltaTime,
                _cellSize,
                _window.Width,
                _window.Height);

            LightingTerrainRequirements lightingRequirements = LightingFramePublisher.ReadRequirements();
            LightingOutputSnapshot lightingOutput = default;
            bool hasLightingOutput = LightingFramePublisher.TryReadLightingOutput(out lightingOutput);

            bool holdingView = _presentationState.IsTeleportPreparing;
            _window.HoldPublication = holdingView;

            long publishStart = TerrainStallReport.Begin();
            if (!_window.TryPublishCompleted(Services, out Exception? publishFailure))
            {
                _fatalBuildError = Diagnostics.ReportBuildFailure(
                    publishFailure,
                    _window.Origin,
                    _mapManager,
                    _textureService,
                    _storage);
                _presentationState.FailTransition(_presentationState.Current.TransitionId);
                return;
            }

            float publishMs = TerrainStallReport.ElapsedMs(publishStart);
            float uploadMs = _window.Commit();
            if (uploadMs > 0f)
            {
                _telemetry.TerrainGPUUploadTimeMs = uploadMs;
            }

            ReportHiddenTerrain();

            long planStart = TerrainStallReport.Begin();
            Vector3 focusPosition = holdingView
                ? _presentationState.Current.Destination
                : _cameraFrame.Camera!.transform.position;
            var planningInput = new TerrainFramePlanningInput(
                Camera: _cameraFrame.Camera!,
                FocusPosition: focusPosition,
                CellSize: _cellSize,
                ViewportPadding: _viewportPadding,
                RequiredLightingPadding: lightingRequirements.RequiredTerrainPaddingCells,
                StableRegionPadding: lightingRequirements.StableLightingPaddingCells,
                CommittedOrigin: _window.ProspectiveOrigin,
                MeshWidth: _window.Width,
                MeshHeight: _window.Height,
                IsInitialized: _window.IsInitialized,
                CellsCommitted: _window.CellsCommitted,
                CPUBuildInFlight: _window.HasCPUBuildInFlight,
                SpeedCellsPerSecond: _cameraFrame.SpeedCellsPerSecond,
                PreparationLatencySeconds: _window.EstimatedPreparationSeconds,
                RetainedLightingViewport: _lightingViewport,
                AllowPartialAdvance: !holdingView,
                HoldingPublishedView: holdingView,
                Storage: _storage,
                MapData: _mapManager,
                ConnectionService: _connectionService,
                Telemetry: _telemetry,
                LoadCircle: new WorldLoadCircle(localPlayer.Position, WorldLoadPolicy.RequiredRadiusCells));
            TerrainFramePlan framePlan = _planner.Plan(planningInput);
            float planMs = TerrainStallReport.ElapsedMs(planStart);
            SetTerrainDrawVisible(!BypassTerrainDraw && _window.CellsCommitted);

            if (!framePlan.ShouldProcess)
            {
                if (!holdingView)
                {
                    _lightingViewport = framePlan.LightingViewport;
                }
                LightingFramePublisher.ValidateLightingOutput(hasLightingOutput, lightingOutput, _window);
                PublishTerrainFrameDemand(framePlan, holdingView);
                TerrainFrameDiagnosticsRecorder.Record(Diagnostics, _telemetry, _planner, stallStart, planMs, 0f, 0f, uploadMs, 0, 0);
                return;
            }

            long dimensionsStart = TerrainStallReport.Begin();
            _window.ApplyDimensions(framePlan.ActiveWindow.Size, framePlan.DimensionsChanged);
            _window.CoalesceDirtyRects();
            float dimensionsMs = TerrainStallReport.ElapsedMs(dimensionsStart);

            int dirtyRectCount = _window.Dirty.Rects.Count;
            long dirtyArea = _window.Dirty.Rects.TotalArea;
            long processStart = TerrainStallReport.Begin();
            if (!_window.Process(
                Services,
                _clientConfigManager,
                framePlan.ActiveWindow.Origin,
                framePlan.DimensionsChanged,
                BypassCPUMeshRebuild,
                _meshRenderer,
                WorldChanges.RequestedContentRevision,
                out Exception? failure))
            {
                float failedProcessMs = publishMs + TerrainStallReport.ElapsedMs(processStart);
                _fatalBuildError = Diagnostics.ReportBuildFailure(
                    failure,
                    framePlan.ActiveWindow.Origin,
                    _mapManager,
                    _textureService,
                    _storage);
                _presentationState.FailTransition(_presentationState.Current.TransitionId);
                TerrainFrameDiagnosticsRecorder.Record(Diagnostics, _telemetry, _planner,
                    stallStart,
                    planMs,
                    dimensionsMs,
                    failedProcessMs,
                    uploadMs,
                    dirtyRectCount,
                    dirtyArea);
                return;
            }

            float processMs = publishMs + TerrainStallReport.ElapsedMs(processStart);

            SetTerrainDrawVisible(!BypassTerrainDraw && _window.CellsCommitted);

            _publishedChangedRegions.Clear();
            _window.TakePublishedChangedRegions(_publishedChangedRegions);
            LightingFramePublisher.PublishCommittedChanges(
                CommittedContentRevision,
                _publishedChangedRegions,
                _window.PendingTextureCellTypes.Count > 0 ||
                    _window.HasUnpublishedTextureRefresh ||
                    _window.NeedsRefresh);

            if (holdingView)
            {
                TerrainReadiness.PublishViewTransitionReadiness(
                    _window,
                    _textureService,
                    _assetLoader,
                    _presentationState);
                LightingFramePublisher.ValidateLightingOutput(hasLightingOutput, lightingOutput, _window);
                PublishTerrainFrameDemand(framePlan, holdingView: true);
                TerrainFrameDiagnosticsRecorder.Record(Diagnostics, _telemetry, _planner,
                    stallStart,
                    planMs,
                    dimensionsMs,
                    processMs,
                    uploadMs,
                    dirtyRectCount,
                    dirtyArea);
                return;
            }

            // Меш показа ставится только по собранному окну: до первой
            // выгрузки текселей его размеры не с чем согласовывать.
            if (_window.CellsCommitted && _window.HasOrigin &&
                _window.Width > 0 && _window.Height > 0)
            {
                _presentation.Update(
                    _planner.Policy,
                    framePlan.CameraViewport,
                    _window.Origin,
                    _window.Width,
                    _window.Height,
                    _cellSize,
                    _meshFilter,
                    _meshRenderer,
                    _sceneObjects,
                    _window.VolumeTopology);
            }

            _lightingViewport = framePlan.LightingViewport;
            LightingFramePublisher.ValidateLightingOutput(hasLightingOutput, lightingOutput, _window);
            PublishTerrainFrameDemand(framePlan, holdingView: false);

            TerrainFrameDiagnosticsRecorder.Record(Diagnostics, _telemetry, _planner,
                stallStart,
                planMs,
                dimensionsMs,
                processMs,
                uploadMs,
                dirtyRectCount,
                dirtyArea);
        }

        private TerrainBuildContext Services => new TerrainBuildContext(
            _storage,
            _mapManager,
            _textureService ?? throw new InvalidOperationException("TerrainRenderer requires ITextureService injection."),
            _telemetry,
            _window.Width,
            _window.Height);
        private void InitializeSceneBindings()
        {
            _meshFilter ??= GetComponent<MeshFilter>();
            _meshRenderer ??= GetComponent<MeshRenderer>();
            _cameraFrame.SetCameraIfMissing(_gameplayCamera?.Camera);

            _window.Driver.Presentation.SetTerrainShader(_terrainShader);
            _window.Driver.Presentation.InitializeShader();
            _window.Attach(
                transform, _sceneObjects, _sortingLayerName,
                _doorOverlaySortingOrder, _cellSize);

            if (_meshRenderer == null)
            {
                return;
            }

            SetTerrainDrawVisible(true);
            _meshRenderer.sortingLayerName = _sortingLayerName;
            _meshRenderer.sortingOrder = _sortingOrder;
        }
        private void OnTextureLoaded(CellType cellType, Texture2D texture)
        {
            Diagnostics.Mark(1 << 9, $"[TerrainDiag] first texture arrived: {cellType}");
            WorldChanges.HandleTextureLoaded(cellType, texture);
        }

        private void OnWorldDataLoaded()
        {
            WorldChanges.HandleWorldDataLoaded(EnsureSubscriptions);
            SetTerrainDrawVisible(false);
        }

        // Фон и блоки — два отдельных рендерера (см. TerrainPresentationWindow).
        // Видимость обязана меняться вместе, иначе при скрытом террейне на
        // экране остаётся один слой блоков.
        private void SetTerrainDrawVisible(bool visible)
        {
            if (_meshRenderer != null)
            {
                _meshRenderer.enabled = visible;
            }

            _presentation.SetBlockVisible(visible);
        }
        private bool TryResolveCamera()
        {
            if (!_cameraFrame.UseCameraCandidate(_gameplayCamera?.Camera))
            {
                Diagnostics.Mark(1 << 2, "[TerrainDiag] camera NULL");
                return false;
            }

            Diagnostics.Mark(1 << 3, $"[TerrainDiag] camera ok: {_cameraFrame.Camera!.name} at {_cameraFrame.Camera.transform.position}");
            return true;
        }
        // Пропавший террейн не обязан бросать исключение: публикацию могли
        // снять штатным путём, а следующая сборка - ждать данных или
        // отменяться. Пока сетка не вернулась, раз в пару секунд пишем, что
        // именно её держит, иначе чёрный экран не оставляет следов.
        private void ReportHiddenTerrain()
        {
            if (_window.CellsCommitted)
            {
                _terrainHiddenSince = -1f;
                return;
            }

            if (!_window.IsInitialized)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (_terrainHiddenSince < 0f)
            {
                _terrainHiddenSince = now;
                return;
            }

            if (now - _terrainHiddenSince < TerrainHiddenReportDelaySeconds ||
                now < _nextTerrainHiddenLogTime)
            {
                return;
            }

            _nextTerrainHiddenLogTime = now + TerrainHiddenReportIntervalSeconds;
            int atlases = _textureService != null ? _textureService.GetAllAtlases().Count : -1;
            Debug.LogWarning(
                $"[TerrainRenderer] Terrain hidden for {now - _terrainHiddenSince:F1}s: " +
                $"state={_window.BuildState}, inFlight={_window.HasCPUBuildInFlight}, " +
                $"needsRefresh={_window.NeedsRefresh}, " +
                $"pendingTextures={_window.PendingTextureCellTypes.Count}, " +
                $"atlases={atlases}, withdrawn={_window.LastWithdrawalReason ?? "-"}, " +
                $"hasOrigin={_window.HasOrigin}, storageReady={_storage?.IsReady ?? false}.");
        }

        private void BeginTerrainWorldGeneration() => WorldChanges.BeginWorldGeneration();

        private void PublishTerrainFrameDemand(TerrainFramePlan framePlan, bool holdingView) =>
            LightingFramePublisher.PublishFrameDemand(
                framePlan,
                holdingView,
                _lightingViewport,
                _window,
                _cameraFrame.Camera,
                _meshRenderer,
                CommittedContentRevision,
                this);
    }
}
