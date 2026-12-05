#nullable enable

using Kern.World.Streaming;
using Kern.World.Terrain;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.World.Streaming;

// Опубликованное окно без поставленного света не должно запирать кадр:
// иначе свет и меш показа не ставятся никогда, и экран остаётся чёрным,
// пока запрос окна не станет готов к сборке.
public sealed class TerrainFramePlanSelectionTests
{
    [Test]
    public void CommittedWindowWithoutLightingYetIsProcessedWhileRequestIsNotResident()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(192, 160));
        var requested = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(256, 192));
        var camera = new RectInt(150, 240, 60, 40);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            requested,
            committed,
            camera,
            retainedLightingViewport: default,
            isRequestedSettled: false,
            hasAnyResidentData: true,
            requestedDimensionsChanged: true,
            cellsCommitted: true,
            cpuBuildInFlight: false,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.ActiveWindow, Is.EqualTo(committed));
        Assert.That(plan.DimensionsChanged, Is.False);
        Assert.That(plan.LightingViewport, Is.EqualTo(camera));
    }

    // Транспорт без запроса регионов присылает чанки сам и только вокруг
    // игрока, поэтому запрошенное окно готово к сборке, даже когда части его
    // ещё нет: иначе окно никогда не уехало бы с первого места.
    [Test]
    public void SettledRequestIsBuiltOnTopOfPublishedWindow()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(224, 160));
        var requested = new StreamingWindow(new Vector2Int(132, 200), new Vector2Int(224, 160));
        var camera = new RectInt(190, 250, 60, 40);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            requested,
            committed,
            camera,
            retainedLightingViewport: default,
            isRequestedSettled: true,
            hasAnyResidentData: true,
            requestedDimensionsChanged: false,
            cellsCommitted: true,
            cpuBuildInFlight: false,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.ActiveWindow, Is.EqualTo(requested));
        Assert.That(plan.LightingViewport, Is.EqualTo(camera));
    }

    // Пока запрошенное окно ещё читается с диска, опубликованный мир не рвётся.
    [Test]
    public void UnsettledRequestKeepsPublishedWindow()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(224, 160));
        var requested = new StreamingWindow(new Vector2Int(132, 200), new Vector2Int(224, 160));
        var camera = new RectInt(190, 250, 60, 40);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            requested,
            committed,
            camera,
            retainedLightingViewport: default,
            isRequestedSettled: false,
            hasAnyResidentData: true,
            requestedDimensionsChanged: false,
            cellsCommitted: true,
            cpuBuildInFlight: false,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.ActiveWindow, Is.EqualTo(committed));
    }

    // Готовность окна не заменяет данные: в месте, где нет ни одного чанка,
    // строить нечего, и опубликованный мир остаётся на экране.
    [Test]
    public void SettledRequestWithoutAnyDataKeepsPublishedWindow()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(224, 160));
        var requested = new StreamingWindow(new Vector2Int(900, 900), new Vector2Int(224, 160));
        var camera = new RectInt(980, 960, 60, 40);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            requested,
            committed,
            camera,
            retainedLightingViewport: default,
            isRequestedSettled: true,
            hasAnyResidentData: false,
            requestedDimensionsChanged: false,
            cellsCommitted: true,
            cpuBuildInFlight: false,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.ActiveWindow, Is.EqualTo(committed));
        Assert.That(plan.LightingViewport, Is.EqualTo(new RectInt(264, 320, 60, 40)));
    }

    // Удержанный вид (телепорт) не отпускается в место, куда не приехал ещё ни
    // один чанк: камера встала бы в сплошную темноту.
    [Test]
    public void HeldViewIsNotReleasedIntoDestinationWithoutAnyData()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(100, 200), new Vector2Int(224, 160));
        var requested = new StreamingWindow(new Vector2Int(900, 900), new Vector2Int(224, 160));
        var destinationCamera = new RectInt(980, 960, 60, 40);
        var heldLightingViewport = new RectInt(130, 230, 60, 40);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            requested,
            committed,
            destinationCamera,
            retainedLightingViewport: heldLightingViewport,
            isRequestedSettled: true,
            hasAnyResidentData: false,
            requestedDimensionsChanged: false,
            cellsCommitted: true,
            cpuBuildInFlight: false,
            holdingPublishedView: true);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.ActiveWindow, Is.EqualTo(committed));
        Assert.That(plan.LightingViewport, Is.EqualTo(heldLightingViewport));
    }

    [Test]
    public void CameraViewportOutsideCommittedWindowKeepsLightingDemandInsideCommittedBounds()
    {
        var calculator = new TerrainViewportCalculator();
        var committed = new StreamingWindow(new Vector2Int(0, 0), new Vector2Int(100, 80));
        var camera = new RectInt(90, -10, 40, 30);

        TerrainFramePlan plan = calculator.SelectFramePlan(
            committed,
            committed,
            camera,
            retainedLightingViewport: default,
            isRequestedSettled: true,
            hasAnyResidentData: true,
            requestedDimensionsChanged: false,
            cellsCommitted: true,
            cpuBuildInFlight: true,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.True);
        Assert.That(plan.LightingViewport, Is.EqualTo(new RectInt(60, 0, 40, 30)));
        Assert.That(plan.LightingViewport.xMin, Is.GreaterThanOrEqualTo(committed.Origin.x));
        Assert.That(plan.LightingViewport.yMin, Is.GreaterThanOrEqualTo(committed.Origin.y));
        Assert.That(plan.LightingViewport.xMax, Is.LessThanOrEqualTo(committed.Origin.x + committed.Size.x));
        Assert.That(plan.LightingViewport.yMax, Is.LessThanOrEqualTo(committed.Origin.y + committed.Size.y));
    }

    [Test]
    public void NothingIsProcessedBeforeTheFirstPublication()
    {
        var calculator = new TerrainViewportCalculator();
        var window = new StreamingWindow(new Vector2Int(0, 0), new Vector2Int(100, 80));

        TerrainFramePlan plan = calculator.SelectFramePlan(
            window,
            window,
            new RectInt(10, 10, 20, 20),
            retainedLightingViewport: default,
            isRequestedSettled: false,
            hasAnyResidentData: false,
            requestedDimensionsChanged: false,
            cellsCommitted: false,
            cpuBuildInFlight: false,
            holdingPublishedView: false);

        Assert.That(plan.ShouldProcess, Is.False);
    }
}
