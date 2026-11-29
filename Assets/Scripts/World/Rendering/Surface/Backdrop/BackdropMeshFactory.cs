#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.World;

/// <summary>
/// Builds the block meshes of the backdrop in scene space: x along the world, y above
/// the ground, z depth from the cut. A block is one world cell, like the cubes of the
/// crust of the reference, whose corners each give way a little, so no two blocks come
/// out alike.
/// </summary>
internal static class BackdropMeshFactory
{
    public const int MaterialStone = 0;
    public const int MaterialPale = 1;
    public const int MaterialLamp = 2;
    public const int MaterialRock = 3;
    public const int MaterialGround = 4;
    public const int MaterialCrust = 5;

    private const float LampSize = 0.22f;
    // Small enough to stay beyond the far plane of the gameplay camera, which must never draw it.
    private const float SkyDomeRadius = 10f;
    private const float AmbientFalloff = 0.18f;

    // A block deep in a stack sits a little in the shade of the blocks above it: each of
    // them, up to this many, takes this share of its light.
    private const float StackedFalloff = 0.03f;
    private const int StackedReach = 6;

    // How far a corner of a cell leaves its place, each way at the most. The blocks come
    // out a little dented and leaning, like the rubble of a heap and not like masonry, and
    // keep the crisp corners of the cubes of the reference.
    public const float Crumple = 0.05f;

    // Albedos in display-linear light. The stone of the ruins breaks from soot to bone:
    // dark brown rubble with a few pale blocks scattered through it, like the ruins of the
    // reference. Its darkest tones keep enough blue to stay stone in the shade of the
    // broken edge, and under the light of the scene the tones keep apart, so a heap reads
    // block by block: a front of the middle tones lies as deep as the dark fronts of the
    // reference and the lit top of the same block as high as its tan tops.
    public static readonly Color[] StoneAlbedos =
    {
        new(0.0125f, 0.0100f, 0.0080f),
        new(0.0240f, 0.0195f, 0.0132f),
        new(0.0480f, 0.0395f, 0.0250f),
        new(0.0800f, 0.0750f, 0.0460f),
        new(0.1500f, 0.1140f, 0.0500f),
        new(0.2350f, 0.1880f, 0.0800f),
        new(0.3600f, 0.3080f, 0.2030f),
    };

    // Share of the blocks that break in each tone of the stone, in the same order: most
    // stone lies in the three dark tones around the middle, the pale ones are scattered.
    public static readonly float[] StoneShares = { 0.07f, 0.21f, 0.26f, 0.23f, 0.14f, 0.06f, 0.03f };

    // How far the tone of a block wanders around the tone it broke in, each way.
    private const float ToneJitter = 0.08f;

    // The pale blocks stay a warm bone, like the pale blocks of the reference.
    private static readonly Color s_paleAlbedo = new(0.34f, 0.29f, 0.19f);

    // The crust under the ruins is the same stone, packed, with the brown of the ground of
    // the 2D world under it.
    private static readonly Color s_crustAlbedo = new(0.135f, 0.110f, 0.055f);

    /// <summary>
    /// Place of a corner of the lattice: its cell, and the corner's own small give to every
    /// side. Every block around the corner gets the same place, so the heap stays closed.
    /// </summary>
    public static Vector3 Corner(Vector3Int cell) => new(
        cell.x + (BackdropContent.Hash01(cell.x, cell.y, cell.z, 211) - 0.5f) * Crumple,
        cell.y + (BackdropContent.Hash01(cell.x, cell.y, cell.z, 223) - 0.5f) * Crumple,
        cell.z + (BackdropContent.Hash01(cell.x, cell.y, cell.z, 227) - 0.5f) * Crumple);

    // One face of a unit cube: the corner and two unit edges whose cross product is the
    // outward normal, so the quad a, a + U, a + U + V, a + V faces outwards. A place on the
    // face has its first coordinate along U where `uvAlongU` holds and along V otherwise,
    // so that the first coordinate always runs sideways and the second one upwards.
    private readonly struct CubeFace
    {
        public CubeFace(Vector3 normal, Vector3 corner, Vector3 alongU, Vector3 alongV, bool uvAlongU)
        {
            Normal = normal;
            Corner = corner;
            AlongU = alongU;
            AlongV = alongV;
            UvAlongU = uvAlongU;
        }

        public Vector3 Normal { get; }
        public Vector3 Corner { get; }
        public Vector3 AlongU { get; }
        public Vector3 AlongV { get; }
        public bool UvAlongU { get; }
    }

    private static readonly CubeFace[] s_cubeFaces =
    {
        new(new Vector3(1f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f), false),
        new(new Vector3(-1f, 0f, 0f), new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f), true),
        new(new Vector3(0f, 1f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f), false),
        new(new Vector3(0f, -1f, 0f), new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f), true),
        new(new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), true),
        new(new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), false),
    };

    // Corner of a quad along its first and second edge: -1 or +1.
    private static readonly Vector2Int[] s_cornerSides =
    {
        new(-1, -1),
        new(1, -1),
        new(1, 1),
        new(-1, 1),
    };

    // Column cache of a ruins chunk, one ring of cells wider than the chunk so that
    // occlusion can be read across the chunk border.
    private readonly struct RuinsSolidity
    {
        private readonly int _firstCell;
        private readonly BackdropContent.RuinsColumn[] _columns;

        public RuinsSolidity(int firstCell, int cellCount)
        {
            _firstCell = firstCell;
            _columns = new BackdropContent.RuinsColumn[(cellCount + 2) * BackdropSceneLayout.RuinsDepthCells];
            for (int x = firstCell - 1; x <= firstCell + cellCount; x++)
            {
                for (int z = 0; z < BackdropSceneLayout.RuinsDepthCells; z++)
                {
                    _columns[(x - _firstCell + 1) * BackdropSceneLayout.RuinsDepthCells + z] = BackdropContent.ReadColumn(x, z);
                }
            }
        }

        public BackdropContent.RuinsColumn Column(int x, int z) =>
            _columns[(x - _firstCell + 1) * BackdropSceneLayout.RuinsDepthCells + z];

        public bool IsSolid(int x, int y, int z)
        {
            if (z < 0 || z >= BackdropSceneLayout.RuinsDepthCells)
            {
                return false;
            }

            int index = (x - _firstCell + 1) * BackdropSceneLayout.RuinsDepthCells + z;
            return index >= 0 && index < _columns.Length && _columns[index].IsSolid(y);
        }
    }

    /// <summary>Ruins of one stretch of the world: blocks, lamps and the crust under them.</summary>
    public static Mesh BuildRuins(int firstCell, int cellCount)
    {
        var writer = new BackdropMeshWriter();
        WriteRuins(writer, firstCell, cellCount);
        return writer.ToMesh($"SurfaceBackdrop Ruins {firstCell}");
    }

    /// <summary>Writes the ruins of one stretch of the world into <paramref name="writer"/>.</summary>
    internal static void WriteRuins(BackdropMeshWriter writer, int firstCell, int cellCount)
    {
        var solidity = new RuinsSolidity(firstCell, cellCount);
        int depth = BackdropSceneLayout.RuinsDepthCells;
        for (int x = firstCell; x < firstCell + cellCount; x++)
        {
            for (int z = 0; z < depth; z++)
            {
                BackdropContent.RuinsColumn column = solidity.Column(x, z);
                for (int y = -column.Hang; y < column.Height; y++)
                {
                    if (!column.IsSolid(y))
                    {
                        continue;
                    }

                    bool isTop = column.Height > 0 && y == column.TopIndex;
                    int material = BackdropContent.BlockMaterial(x, y, z, isTop);
                    Color albedo = material == MaterialPale ? s_paleAlbedo : StoneTone(x, y, z);
                    // Blocks deep in a stack sit in the shade of the ones above them.
                    float shade = 1f - StackedFalloff * Mathf.Min(column.Above(y), StackedReach);
                    foreach (CubeFace face in s_cubeFaces)
                    {
                        // The eye of the backdrop always looks into the depth from in front
                        // of the cut, so it never sees the back of a block. Under the surface
                        // line only the blocks at the cut answer a ray, the 2D world lies
                        // behind everything farther back, so no other block shows its
                        // underside.
                        if (face.Normal.z > 0.5f
                            || (face.Normal.y < -0.5f && z >= BackdropSceneLayout.CrustSetback))
                        {
                            continue;
                        }

                        Vector3Int outward = Vector3Int.RoundToInt(face.Normal);
                        if (solidity.IsSolid(x + outward.x, y + outward.y, z + outward.z))
                        {
                            continue;
                        }

                        AddBlockFace(
                            writer, new Vector3Int(x, y, z), face, albedo, material, shade, BlockTexture(x, y, z),
                            in solidity);
                    }
                }

                if (BackdropContent.HasLamp(x, z, column))
                {
                    AddLamp(writer, x, column.TopIndex + 1, z);
                }
            }
        }

        AddCrust(writer, firstCell, cellCount);
    }

    /// <summary>
    /// The cut face of the ground under the ruins, as a draw group of its own: it hangs
    /// below the surface line behind the foundation blocks and fades into the 2D world.
    /// One quad per cell; its corners carry the depth of the broken edge around them in
    /// place of the detail seed, so the shadow of the overhang follows the heaps.
    /// </summary>
    private static void AddCrust(BackdropMeshWriter writer, int firstCell, int cellCount)
    {
        float z = BackdropSceneLayout.CrustSetback;
        float bottom = -BackdropSceneLayout.CrustDepth;
        for (int x = firstCell; x < firstCell + cellCount; x++)
        {
            float near = EdgeDepth(x);
            float far = EdgeDepth(x + 1);
            writer.AddFace(
                new Vector3(x, bottom, z),
                new Vector3(x, 0f, z),
                new Vector3(x + 1f, 0f, z),
                new Vector3(x + 1f, bottom, z),
                Vector3.back,
                s_crustAlbedo,
                MaterialCrust,
                stackalloc float[] { 1f, 1f, 1f, 1f },
                default,
                default,
                stackalloc float[] { near, near, far, far },
                BackdropMeshWriter.Crust);
        }
    }

    // Depth in cells of the broken edge at the boundary before the cell <paramref name="x"/>:
    // the mean hang of the blocks of the cut on either side of it.
    private static float EdgeDepth(int x) => (BackdropContent.Hang(x - 1) + BackdropContent.Hang(x)) * 0.5f;

    /// <summary>
    /// Tone of the stone of the block on a cell, drawn once for the cell: the same block
    /// never changes colour, however the world is chunked.
    /// </summary>
    public static Color StoneAlbedo(int x, int y, int z)
    {
        float roll = BackdropContent.Hash01(x, y, z, 97);
        float upto = 0f;
        for (int tone = 0; tone < StoneAlbedos.Length; tone++)
        {
            upto += StoneShares[tone];
            if (roll < upto)
            {
                return StoneAlbedos[tone];
            }
        }

        return StoneAlbedos[^1];
    }

    // The tone of a block, a little darker or lighter than the tone it broke in, so that two
    // blocks of one tone still read as two blocks.
    private static Color StoneTone(int x, int y, int z) =>
        StoneAlbedo(x, y, z) * (1f + (BackdropContent.Hash01(x, y, z, 113) - 0.5f) * 2f * ToneJitter);

    /// <summary>
    /// The stretch of the texture of the stone that the block on a cell shows, and whether
    /// a crack runs through it, drawn once for the cell.
    /// </summary>
    private static Vector3 BlockTexture(int x, int y, int z) => new(
        BackdropContent.Hash01(x, y, z, 101) * 7f,
        BackdropContent.Hash01(x, y, z, 103) * 7f,
        BackdropContent.Hash01(x, y, z, 107) < 0.5f ? 1f : 0f);

    /// <summary>Sphere around the eye that every view ray of the sky shader crosses.</summary>
    public static Mesh BuildSkyDome()
    {
        const int sides = 16;
        const int rings = 12;
        var vertices = new Vector3[(rings + 1) * (sides + 1)];
        for (int ring = 0; ring <= rings; ring++)
        {
            float phi = Mathf.PI * ring / rings;
            for (int side = 0; side <= sides; side++)
            {
                float theta = 2f * Mathf.PI * side / sides;
                vertices[ring * (sides + 1) + side] = new Vector3(
                    Mathf.Sin(phi) * Mathf.Cos(theta),
                    Mathf.Cos(phi),
                    Mathf.Sin(phi) * Mathf.Sin(theta)) * SkyDomeRadius;
            }
        }

        var triangles = new List<int>(rings * sides * 6);
        for (int ring = 0; ring < rings; ring++)
        {
            for (int side = 0; side < sides; side++)
            {
                int a = ring * (sides + 1) + side;
                int b = a + sides + 1;
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(a + 1);
                triangles.Add(a + 1);
                triangles.Add(b);
                triangles.Add(b + 1);
            }
        }

        var mesh = new Mesh
        {
            name = "SurfaceBackdrop Sky Dome",
            hideFlags = HideFlags.DontSave,
        };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0, false);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (SkyDomeRadius * 2f));
        return mesh;
    }

    /// <summary>
    /// A visible face of a block, on the corners of the crumpled lattice. Each corner
    /// carries the voxel occlusion from the three blocks that can lean on it one cell in
    /// front of the face, times `shade`, the share of light left to a block by the blocks
    /// stacked above it, and its place on the face.
    /// </summary>
    private static void AddBlockFace(
        BackdropMeshWriter writer,
        Vector3Int cell,
        in CubeFace face,
        Color albedo,
        int material,
        float shade,
        Vector3 block,
        in RuinsSolidity solidity)
    {
        Vector3Int front = cell + Vector3Int.RoundToInt(face.Normal);
        Vector3Int edgeU = Vector3Int.RoundToInt(face.AlongU);
        Vector3Int edgeV = Vector3Int.RoundToInt(face.AlongV);
        Span<float> ambient = stackalloc float[s_cornerSides.Length];
        Span<Vector2> faceUv = stackalloc Vector2[s_cornerSides.Length];
        Span<Vector3> blockData = stackalloc Vector3[s_cornerSides.Length];
        for (int corner = 0; corner < s_cornerSides.Length; corner++)
        {
            Vector2Int side = s_cornerSides[corner];
            int stepUx = side.x * edgeU.x;
            int stepUy = side.x * edgeU.y;
            int stepUz = side.x * edgeU.z;
            int stepVx = side.y * edgeV.x;
            int stepVy = side.y * edgeV.y;
            int stepVz = side.y * edgeV.z;
            bool alongU = solidity.IsSolid(front.x + stepUx, front.y + stepUy, front.z + stepUz);
            bool alongV = solidity.IsSolid(front.x + stepVx, front.y + stepVy, front.z + stepVz);
            bool diagonal = solidity.IsSolid(
                front.x + stepUx + stepVx, front.y + stepUy + stepVy, front.z + stepUz + stepVz);
            int occluders = alongU && alongV ? 3 : (alongU ? 1 : 0) + (alongV ? 1 : 0) + (diagonal ? 1 : 0);
            ambient[corner] = (1f - AmbientFalloff * occluders) * shade;

            // Along the first edge of the face a corner lies at 0 or 1 of the coordinate
            // that runs along it, whichever of the two that is.
            float along = side.x * 0.5f + 0.5f;
            float across = side.y * 0.5f + 0.5f;
            faceUv[corner] = face.UvAlongU ? new Vector2(along, across) : new Vector2(across, along);
            blockData[corner] = block;
        }

        Vector3Int cornerCell = cell + Vector3Int.RoundToInt(face.Corner);
        Vector3 a = Corner(cornerCell);
        Vector3 b = Corner(cornerCell + edgeU);
        Vector3 c = Corner(cornerCell + edgeU + edgeV);
        Vector3 d = Corner(cornerCell + edgeV);
        writer.AddFace(
            a, b, c, d, FaceNormal(a, b, c, d, face.Normal), albedo, material, ambient, faceUv, blockData,
            default, BackdropMeshWriter.Surfaces);
    }

    // A small cube of light on the top of the block on a cell behind the cut.
    private static void AddLamp(BackdropMeshWriter writer, int x, int top, int z)
    {
        float low = 0.5f - LampSize * 0.5f;

        // The lamp stands on the top of its block, wherever the corners of that top gave.
        float height = (Corner(new Vector3Int(x, top, z)).y + Corner(new Vector3Int(x + 1, top, z)).y
            + Corner(new Vector3Int(x, top, z + 1)).y + Corner(new Vector3Int(x + 1, top, z + 1)).y) * 0.25f;
        Vector3 centre = new Vector3(x + low, height, z + low);
        foreach (CubeFace face in s_cubeFaces)
        {
            if (face.Normal.y < -0.5f || face.Normal.z > 0.5f)
            {
                continue;
            }

            Vector3 corner = centre + Vector3.Scale(face.Corner, Vector3.one * LampSize);
            Vector3 alongU = Vector3.Scale(face.AlongU, Vector3.one * LampSize);
            Vector3 alongV = Vector3.Scale(face.AlongV, Vector3.one * LampSize);
            writer.AddFace(corner, corner + alongU, corner + alongU + alongV, corner + alongV,
                face.Normal, Color.white, MaterialLamp, 1f);
        }
    }

    /// <summary>
    /// Outward normal of the quad a, b, c, d around its perimeter, which need not be flat;
    /// it never turns against `outward`, the normal of the face before the crumple.
    /// </summary>
    private static Vector3 FaceNormal(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        Vector3 normal = Edge(a, b) + Edge(b, c) + Edge(c, d) + Edge(d, a);
        if (normal.sqrMagnitude < 1e-10f)
        {
            return outward;
        }

        normal.Normalize();
        return Vector3.Dot(normal, outward) < 0f ? -normal : normal;
    }

    private static Vector3 Edge(Vector3 from, Vector3 to) => new(
        (from.y - to.y) * (from.z + to.z),
        (from.z - to.z) * (from.x + to.x),
        (from.x - to.x) * (from.y + to.y));
}
