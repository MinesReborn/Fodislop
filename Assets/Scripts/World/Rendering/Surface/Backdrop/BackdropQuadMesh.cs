#nullable enable

using UnityEngine;

namespace Kern.World;

/// <summary>
/// The quad that prints the 3D backdrop target. It always covers exactly the view of the
/// gameplay camera, so every target pixel lands on its screen pixel.
/// </summary>
internal static class BackdropQuadMesh
{
    private static readonly Vector3[] s_vertices = new Vector3[4];
    private static readonly Vector2[] s_uv =
    {
        new(0f, 0f),
        new(0f, 1f),
        new(1f, 0f),
        new(1f, 1f),
    };
    private static readonly int[] s_triangles = { 0, 1, 2, 3, 2, 1 };

    /// <summary>Nothing is printed until the backdrop has been placed for the first time.</summary>
    public static void Clear(Mesh mesh) => mesh.Clear(keepVertexLayout: false);

    public static void Update(Mesh mesh, Camera gameplay)
    {
        float halfHeight = gameplay.orthographicSize;
        float halfWidth = halfHeight * gameplay.aspect;
        Vector3 centre = gameplay.transform.position;
        float left = centre.x - halfWidth;
        float right = centre.x + halfWidth;
        float bottom = centre.y - halfHeight;
        float top = centre.y + halfHeight;
        s_vertices[0] = new Vector3(left, bottom, 0f);
        s_vertices[1] = new Vector3(left, top, 0f);
        s_vertices[2] = new Vector3(right, bottom, 0f);
        s_vertices[3] = new Vector3(right, top, 0f);
        mesh.SetVertices(s_vertices);
        mesh.SetUVs(0, s_uv);
        mesh.SetTriangles(s_triangles, 0, calculateBounds: false);
        mesh.bounds = new Bounds(
            new Vector3(centre.x, centre.y, 0f),
            new Vector3(halfWidth * 2f, halfHeight * 2f, 1f));
    }
}
