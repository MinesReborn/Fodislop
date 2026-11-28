#nullable enable

using Kern.World;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.World;

public sealed class BackdropCameraPoseTests
{
    private static Vector2 CellsFromCameraCentre(
        BackdropCameraPose pose,
        float aspect,
        float orthographicSize,
        Vector3 scenePoint)
    {
        Matrix4x4 view = Matrix4x4.TRS(pose.Eye, pose.Rotation, Vector3.one).inverse;
        Matrix4x4 projection = Matrix4x4.Perspective(pose.VerticalFieldOfView, aspect, 0.5f, 6000f);
        Vector4 clip = projection * view * new Vector4(scenePoint.x, scenePoint.y, scenePoint.z, 1f);
        return new Vector2(
            clip.x / clip.w * orthographicSize * aspect,
            clip.y / clip.w * orthographicSize);
    }

    [TestCase(7f, 1f, 2.14f)]
    [TestCase(22f, -3f, 2.33f)]
    [TestCase(30f, 60f, 1.6f)]
    [TestCase(3f, 0f, 1f)]
    public void FrontPlaneBlock_IsOneGameplayCell_AndItsBaseSitsOnTheSurfaceLine(
        float orthographicSize,
        float cameraHeightAboveSurface,
        float aspect)
    {
        const float CameraX = 40f;
        BackdropCameraPose pose = BackdropCameraPose.Compute(CameraX, cameraHeightAboveSurface, orthographicSize);

        foreach (float x in new[] { -20f, 0f, 37.5f })
        {
            Vector2 left = CellsFromCameraCentre(pose, aspect, orthographicSize, new Vector3(x, 0f, 0f));
            Vector2 right = CellsFromCameraCentre(pose, aspect, orthographicSize, new Vector3(x + 1f, 0f, 0f));
            Vector2 top = CellsFromCameraCentre(pose, aspect, orthographicSize, new Vector3(x, 1f, 0f));
            Assert.That(right.x - left.x, Is.EqualTo(1f).Within(1e-3f),
                "A block on the front plane is one cell wide on the gameplay screen.");
            Assert.That(left.x, Is.EqualTo(x - CameraX).Within(1e-3f),
                "The scene is anchored to the world: its x is the world cell.");
            Assert.That(left.y, Is.EqualTo(-cameraHeightAboveSurface).Within(1e-3f),
                "The ground of the scene lands on the surface line at every camera height.");
            Assert.That(top.y - left.y, Is.EqualTo(1f).Within(0.08f),
                "The front face of the block is about one cell tall.");
        }
    }

    [TestCase(3f, 1f)]
    [TestCase(7f, 1f)]
    [TestCase(16f, 1f)]
    [TestCase(22f, -2f)]
    [TestCase(30f, 0f)]
    public void VerticalFieldOfView_NeverExceedsSixtyDegrees(float orthographicSize, float cameraHeightAboveSurface)
    {
        BackdropCameraPose pose = BackdropCameraPose.Compute(0f, cameraHeightAboveSurface, orthographicSize);

        Assert.That(pose.VerticalFieldOfView, Is.InRange(1f, 60f + 1e-3f));
        Assert.That(pose.Eye.y, Is.GreaterThan(0f), "The eye stays above the ground of the scene.");
    }

    [Test]
    public void WorldAnchoredPose_DoesNotDependOnCameraX()
    {
        BackdropCameraPose left = BackdropCameraPose.Compute(-300f, 1f, 7f);
        BackdropCameraPose right = BackdropCameraPose.Compute(900f, 1f, 7f);

        Assert.That(right.Eye.y, Is.EqualTo(left.Eye.y).Within(1e-4f));
        Assert.That(right.Eye.z, Is.EqualTo(left.Eye.z).Within(1e-4f));
        Assert.That(right.Eye.x, Is.EqualTo(900f).Within(1e-4f));
        Assert.That(right.VerticalFieldOfView, Is.EqualTo(left.VerticalFieldOfView).Within(1e-4f));
    }
}
