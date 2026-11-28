#nullable enable

using UnityEngine;

namespace Kern.World;

/// <summary>Fixed layout of the 3D backdrop scene, shared by its camera, content and streamer.</summary>
internal static class BackdropSceneLayout
{
    // World depth of the cut in front of the nearest block row. The gameplay camera's far
    // plane (1000) ends before it, so the 2D camera never draws the backdrop meshes.
    public const float FrontDepth = 1200f;

    public const float PitchDegrees = 14f;
    public const float MinDistance = 16f;

    // Half of the vertical field of view never exceeds 30 degrees: beyond that the eye
    // dollies back instead of widening further.
    public const float MaxHalfFieldTangent = 0.57735f;

    public const int RuinsChunkCells = 16;
    public const int RuinsDepthCells = 48;

    // The cut face of the ground under the ruins hangs this far behind the front faces of
    // the nearest block row and spans this many cells below the surface line; it has faded
    // out before its lower edge.
    public const float CrustSetback = 0.25f;
    public const float CrustDepth = 9f;

    public const float FarChunkCells = 128f;
    public const float FarEndDepth = 360f;
    public const float GroundEndDepth = 900f;

    public const float SunDiscElevationDegrees = 9.5f;
    public const float SunDiscAzimuthDegrees = 10.6f;
    public const float SunDiscRadiusDegrees = 0.5f;

    // The key is the sun. It stands low behind the ruins, so only the tops of the blocks
    // and the ground catch it, and every face the player looks at keeps to the shade.
    public const float KeyLightElevationDegrees = SunDiscElevationDegrees;
    public const float KeyLightStrength = 2.4f;

    // The fill of the ruins. The sun stands behind them and leaves every face the player
    // looks at in shade, so the blocks take a soft light of its own: from this high and
    // from the side of the viewer, this many degrees to the left of its axis, this strong.
    // It comes mostly from above: the tops and the crowns of the blocks catch about twice
    // as much of it as the fronts, so every block reads as lit from above with its face in
    // half-shade, like the blocks of the heaps in the reference.
    public const float FillLightElevationDegrees = 75f;
    public const float FillLightSideDegrees = 32f;
    public const float FillLightStrength = 1.3f;

    /// <summary>xyz = direction towards the fill of the ruins, w = its strength.</summary>
    public static Vector4 FillLight
    {
        get
        {
            float elevation = FillLightElevationDegrees * Mathf.Deg2Rad;
            float side = FillLightSideDegrees * Mathf.Deg2Rad;
            return new Vector4(
                -Mathf.Sin(side) * Mathf.Cos(elevation),
                Mathf.Sin(elevation),
                -Mathf.Cos(side) * Mathf.Cos(elevation),
                FillLightStrength);
        }
    }
}
