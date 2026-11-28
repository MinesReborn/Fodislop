#nullable enable

using System;
using UnityEngine;

namespace Kern.World;

/// <summary>
/// Perspective camera of the backdrop for one state of the orthographic gameplay camera.
/// A one-cell block on the front plane projects to one gameplay cell and the ground of the
/// scene lands on the surface line, at every zoom and camera height.
/// </summary>
internal readonly struct BackdropCameraPose
{
    /// <summary>Scene space: x along the world, y above the ground, z depth from the cut.</summary>
    public Vector3 Eye { get; }

    public Quaternion Rotation { get; }
    public float VerticalFieldOfView { get; }

    /// <summary>Horizontal distance from the eye to the front plane.</summary>
    public float Distance { get; }

    private BackdropCameraPose(Vector3 eye, float distance, float verticalFieldOfView)
    {
        Eye = eye;
        Distance = distance;
        VerticalFieldOfView = verticalFieldOfView;
        Rotation = Quaternion.Euler(BackdropSceneLayout.PitchDegrees, 0f, 0f);
    }

    public static BackdropCameraPose Compute(
        float cameraX,
        float cameraHeightAboveSurface,
        float orthographicSize)
    {
        if (orthographicSize <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(orthographicSize),
                orthographicSize,
                "The gameplay camera needs a positive orthographic size.");
        }

        float pitch = BackdropSceneLayout.PitchDegrees * Mathf.Deg2Rad;
        float pitchSine = Mathf.Sin(pitch);
        float pitchCosine = Mathf.Cos(pitch);
        float distance = Mathf.Max(
            BackdropSceneLayout.MinDistance,
            (orthographicSize / BackdropSceneLayout.MaxHalfFieldTangent -
                cameraHeightAboveSurface * Mathf.Tan(pitch)) * pitchCosine);
        float eyeHeight = (distance * pitchSine + cameraHeightAboveSurface) / pitchCosine;
        float frontDepth = eyeHeight * pitchSine + distance * pitchCosine;
        return new BackdropCameraPose(
            new Vector3(cameraX, eyeHeight, -distance),
            distance,
            2f * Mathf.Atan(orthographicSize / frontDepth) * Mathf.Rad2Deg);
    }

    /// <summary>Depth of the front plane along the view axis.</summary>
    public float FrontDepth(float orthographicSize) =>
        orthographicSize / Mathf.Tan(VerticalFieldOfView * 0.5f * Mathf.Deg2Rad);

    /// <summary>
    /// Half of the gameplay cells that stay visible sideways at `depth` cells behind the
    /// front plane, measured where the ground is.
    /// </summary>
    public float VisibleHalfWidth(float aspect, float orthographicSize, float depth)
    {
        float pitch = BackdropSceneLayout.PitchDegrees * Mathf.Deg2Rad;
        float axisDepth = FrontDepth(orthographicSize) + depth * Mathf.Cos(pitch);
        return orthographicSize * aspect * axisDepth / FrontDepth(orthographicSize);
    }
}
