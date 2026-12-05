#nullable enable

using Kern.Core;
using Kern.World.Streaming;
using UnityEngine;

namespace Kern.World.Terrain;

public sealed class TerrainViewportCalculator
{
    private readonly StreamingGovernor _streamingGovernor =
        new(StreamingPolicy.Default);
    private bool _invalidGridPositionLogged;

    public StreamingPolicy Policy => _streamingGovernor.Policy;

    public StreamingPlan LastPlan { get; private set; }

    public void CalculateDimensions(
        Camera camera,
        float cellSize,
        int baseViewportPadding,
        int requiredLightingPadding,
        int stableRegionPadding,
        int currentMeshWidth,
        int currentMeshHeight,
        bool isInitialized,
        out int meshWidth,
        out int meshHeight,
        out int effectivePadding,
        out int requestedWidth,
        out int requestedHeight,
        out bool dimensionsChanged)
    {
        StreamingPolicy policy = _streamingGovernor.Policy;
        effectivePadding = policy.ResolveEffectivePadding(
            baseViewportPadding,
            requiredLightingPadding,
            stableRegionPadding);

        // Сетка считается на кадр максимального отдаления, а не текущий кадр.
        // Она же — поле препятствий и регион освещения: при размере от зума
        // приближение давало сетку меньше области света, за её краем поле было
        // пустым, и свет перестраивался при каждой перепривязке сетки.
        float sizingOrthographicSize = Mathf.Max(
            camera.orthographicSize,
            GameplayCameraDefaults.MaximumOrthographicSize);
        int rawRequestedWidth = Mathf.CeilToInt(
            (sizingOrthographicSize * 2 * camera.aspect) / cellSize) + (effectivePadding * 2);
        int rawRequestedHeight = Mathf.CeilToInt(
            (sizingOrthographicSize * 2) / cellSize) + (effectivePadding * 2);
        requestedWidth = policy.QuantizeDimensionWithHeadroom(rawRequestedWidth);
        requestedHeight = policy.QuantizeDimensionWithHeadroom(rawRequestedHeight);

        int targetWidth = policy.SelectWindowDimension(
            requestedWidth,
            currentMeshWidth,
            isInitialized);
        int targetHeight = policy.SelectWindowDimension(
            requestedHeight,
            currentMeshHeight,
            isInitialized);

        dimensionsChanged = targetWidth != currentMeshWidth || targetHeight != currentMeshHeight;
        meshWidth = targetWidth;
        meshHeight = targetHeight;
    }

    /// <param name="focusPosition">
    /// Центр кадра, под который ставится окно: камера, а во время перехода
    /// вида (телепорт) — место назначения, куда камера встанет.
    /// </param>
    public Vector2Int ResolveGridPosition(
        Camera camera,
        Vector3 focusPosition,
        float cellSize,
        int meshWidth,
        int meshHeight,
        int requestedWidth,
        int requestedHeight,
        int effectivePadding,
        bool dimensionsChanged,
        Vector2Int lastGridPos,
        float speedCellsPerSecond,
        float preparationLatencySeconds,
        bool centerOnFocus,
        out int viewportMinX,
        out int viewportMinY,
        out int viewportWidth,
        out int viewportHeight)
    {
        StreamingPolicy policy = _streamingGovernor.Policy;
        Vector3 camPos = focusPosition;
        Vector2Int desiredGridPos = new(
            Mathf.FloorToInt(camPos.x / cellSize) - (meshWidth / 2),
            Mathf.FloorToInt(camPos.y / cellSize) - (meshHeight / 2));

        // Видимое окно — реальный кадр камеры: рисуется только то, что на экране.
        viewportWidth = Mathf.Clamp(
            Mathf.CeilToInt((camera.orthographicSize * 2 * camera.aspect) / cellSize),
            2,
            Mathf.Max(2, requestedWidth - (effectivePadding * 2)));
        viewportHeight = Mathf.Clamp(
            Mathf.CeilToInt((camera.orthographicSize * 2) / cellSize),
            2,
            Mathf.Max(2, requestedHeight - (effectivePadding * 2)));
        viewportMinX = Mathf.FloorToInt(camPos.x / cellSize) - (viewportWidth / 2);
        viewportMinY = Mathf.FloorToInt(camPos.y / cellSize) - (viewportHeight / 2);

        // Переход вида: окно встаёт сразу на место назначения, а не
        // догоняет его по кванту за шаг, — но только если кадр назначения в
        // окне не помещается: доезжающий робот не должен перезапускать сборку.
        const int PresentationMarginCells = 4;
        bool focusOutsideWindow = lastGridPos.x == int.MinValue ||
            !policy.ContainsViewportWithMargin(
                new Vector2Int(meshWidth, meshHeight),
                new Vector2Int(viewportMinX, viewportMinY) - lastGridPos,
                new Vector2Int(viewportWidth, viewportHeight),
                PresentationMarginCells);
        Vector2Int targetOrigin = _streamingGovernor.SelectTargetOrigin(
            lastGridPos,
            desiredGridPos,
            new Vector2Int(viewportMinX, viewportMinY),
            new Vector2Int(viewportWidth, viewportHeight),
            new Vector2Int(meshWidth, meshHeight),
            dimensionsChanged || (centerOnFocus && focusOutsideWindow),
            reanchorMarginCells: policy.ResolvePrefetchMarginCells(
                new Vector2Int(meshWidth, meshHeight),
                new Vector2Int(viewportWidth, viewportHeight),
                policy.ResolveSpeedLeadCells(speedCellsPerSecond, preparationLatencySeconds)));
        var currentWindow = new StreamingWindow(
            lastGridPos,
            new Vector2Int(meshWidth, meshHeight));
        LastPlan = _streamingGovernor.Plan(
            currentWindow,
            targetOrigin,
            new Vector2Int(meshWidth, meshHeight),
            dimensionsChanged);
        Vector2Int currentGridPos = LastPlan.Target.Origin;

        if (currentGridPos.x == int.MinValue || currentGridPos.y == int.MinValue)
        {
            if (!_invalidGridPositionLogged)
            {
                _invalidGridPositionLogged = true;
                Debug.LogWarning(
                    $"[TerrainViewportCalculator] Invalid terrain grid position {currentGridPos}. " +
                    $"Camera position={camPos}; desired grid={desiredGridPos}; " +
                    $"last grid={lastGridPos}; dimensions={meshWidth}x{meshHeight}.");
            }

            currentGridPos = desiredGridPos;
            LastPlan = new StreamingPlan(
                StreamingPlanKind.FullRebuild,
                currentWindow,
                new StreamingWindow(currentGridPos, new Vector2Int(meshWidth, meshHeight)),
                currentGridPos - lastGridPos);
        }

        return currentGridPos;
    }

    public TerrainFramePlan SelectFramePlan(
        StreamingWindow requestedWindow,
        StreamingWindow committedWindow,
        RectInt cameraViewport,
        RectInt retainedLightingViewport,
        bool isRequestedSettled,
        bool hasAnyResidentData,
        bool requestedDimensionsChanged,
        bool cellsCommitted,
        bool cpuBuildInFlight,
        bool holdingPublishedView)
    {
        // В запрошенном месте нет ни одного чанка: готово оно к сборке или нет,
        // строить нечего.
        if (!hasAnyResidentData)
        {
            // Первый CPU-билд нужно опрашивать до появления закоммиченного
            // окна: иначе ShouldProcess остаётся false навсегда и завершённая
            // задача так и не публикует результат.
            if (cpuBuildInFlight)
            {
                return new TerrainFramePlan(
                    requestedWindow,
                    committedWindow,
                    requestedWindow,
                    cameraViewport,
                    cameraViewport,
                    DimensionsChanged: requestedDimensionsChanged,
                    ShouldProcess: true);
            }

            // Данных в окне нет вовсе: кадр стоит, пока не приедет первая
            // пачка чанков.
            if (!cellsCommitted)
            {
                return new TerrainFramePlan(
                    requestedWindow,
                    committedWindow,
                    committedWindow,
                    cameraViewport,
                    retainedLightingViewport,
                    DimensionsChanged: false,
                    ShouldProcess: false);
            }

            // Свет следует фактическому viewport камеры; при удержании
            // опубликованного вида сохраняется его последняя область.
            // Удержанный вид (телепорт) не отпускается в место, куда не приехал
            // ещё ни один чанк: камера встала бы в сплошную темноту.
            RectInt lightingViewport = TerrainLightingViewportPolicy.ResolveLightingViewport(
                cameraViewport,
                retainedLightingViewport,
                holdingPublishedView);
            if (lightingViewport.width <= 0 || lightingViewport.height <= 0 ||
                !Contains(committedWindow, lightingViewport))
            {
                lightingViewport = ClampInto(cameraViewport, committedWindow);
            }

            // Keep processing the committed window, including dirty terrain
            // and the dynamic light's exact position. Lighting follows the real
            // camera while a build is pending; only a held presentation retains
            // its previously committed lighting viewport.
            return new TerrainFramePlan(
                requestedWindow,
                committedWindow,
                committedWindow,
                cameraViewport,
                lightingViewport,
                DimensionsChanged: false,
                ShouldProcess: true);
        }

        // Данные запрошенного окна готовы: всё в памяти, либо недостающее само
        // не приедет, и дыры зарастут, когда сервер их пришлёт. Строим его.
        if (isRequestedSettled && !cpuBuildInFlight)
        {
            return new TerrainFramePlan(
                requestedWindow,
                committedWindow,
                requestedWindow,
                cameraViewport,
                cameraViewport,
                DimensionsChanged: requestedDimensionsChanged,
                ShouldProcess: true);
        }

        // Запрошенное окно ещё ждёт данные. Уже опубликованный мир не рвём:
        // продолжаем его обрабатывать (свет — по кадру камеры внутри него),
        // пока они не доедут.
        if (cellsCommitted)
        {
            RectInt lightingViewport = TerrainLightingViewportPolicy.ResolveLightingViewport(
                cameraViewport,
                retainedLightingViewport,
                holdingPublishedView);
            if (lightingViewport.width <= 0 || lightingViewport.height <= 0 ||
                !Contains(committedWindow, lightingViewport))
            {
                lightingViewport = ClampInto(cameraViewport, committedWindow);
            }

            return new TerrainFramePlan(
                requestedWindow,
                committedWindow,
                committedWindow,
                cameraViewport,
                lightingViewport,
                DimensionsChanged: false,
                ShouldProcess: true);
        }

        // Ничего ещё не опубликовано, но приехал хоть первый пакет чанков:
        // строим запрошенное окно. Недогруженные места остаются пустыми и
        // зарастают по мере прихода данных (ChunkLoaded → dirty → TryPatch).
        return new TerrainFramePlan(
            requestedWindow,
            committedWindow,
            requestedWindow,
            cameraViewport,
            cameraViewport,
            DimensionsChanged: requestedDimensionsChanged,
            ShouldProcess: true);
    }

    // Прямоугольник сдвигается (а если не влезает — обрезается) так, чтобы
    // лежать внутри окна.
    private static RectInt ClampInto(RectInt rect, StreamingWindow window)
    {
        int width = Mathf.Min(rect.width, window.Size.x);
        int height = Mathf.Min(rect.height, window.Size.y);
        int x = Mathf.Clamp(rect.x, window.Origin.x, window.Origin.x + window.Size.x - width);
        int y = Mathf.Clamp(rect.y, window.Origin.y, window.Origin.y + window.Size.y - height);
        return new RectInt(x, y, width, height);
    }

    private static bool Contains(StreamingWindow window, RectInt viewport) =>
        viewport.width > 0 && viewport.height > 0 &&
        viewport.x >= window.Origin.x && viewport.y >= window.Origin.y &&
        (long)viewport.x + viewport.width <= (long)window.Origin.x + window.Size.x &&
        (long)viewport.y + viewport.height <= (long)window.Origin.y + window.Size.y;
}
