#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Kern.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Kern.Tests.World;

public sealed class BackdropContentTests
{
    private const int FirstCell = -32;
    private const int CellCount = 64;
    private const int HalfCells = 200;

    // Rows of the depth over which the heaps stand, where the jumble of the cubes is measured.
    private const int HeapRows = 10;

    [Test]
    public void Ruins_CornersSitOnTheCrumpledCells_AndOnlyTheBlocksAtTheCutHangBelowTheGround()
    {
        Mesh mesh = BackdropMeshFactory.BuildRuins(FirstCell, CellCount);
        try
        {
            Vector3[] vertices = mesh.vertices;
            Vector2[] data = mesh.uv;
            Assert.That(vertices.Length, Is.GreaterThan(0));
            Assert.That(data.Length, Is.EqualTo(vertices.Length));
            var faceUvs = new List<Vector2>();
            mesh.GetUVs(1, faceUvs);
            var blockTextures = new List<Vector3>();
            mesh.GetUVs(2, blockTextures);
            Assert.That(faceUvs.Count, Is.EqualTo(vertices.Length));
            Assert.That(blockTextures.Count, Is.EqualTo(vertices.Length));
            int hanging = 0;
            int crumpled = 0;
            int blocks = 0;
            int crust = 0;
            var corners = new Dictionary<Vector3Int, Vector3>();
            for (int index = 0; index < vertices.Length; index++)
            {
                Vector3 vertex = vertices[index];
                if (Mathf.Abs(data[index].x - BackdropMeshFactory.MaterialCrust) < 0.5f)
                {
                    crust++;
                    Assert.That(vertex.z, Is.EqualTo(BackdropSceneLayout.CrustSetback).Within(1e-5f));
                    Assert.That(vertex.y, Is.EqualTo(0f).Within(1e-5f).Or.EqualTo(-BackdropSceneLayout.CrustDepth).Within(1e-5f));
                    Assert.That(vertex.x, Is.EqualTo(Mathf.Round(vertex.x)).Within(1e-4f));
                    Assert.That(vertex.x, Is.InRange(FirstCell, FirstCell + CellCount));
                    Assert.That(
                        data[index].y,
                        Is.InRange(0f, BackdropContent.DeepestHang),
                        "A crust corner carries the depth of the edge around its cell.");
                    continue;
                }

                if (Mathf.Abs(data[index].x - BackdropMeshFactory.MaterialLamp) < 0.5f)
                {
                    continue;
                }

                Assert.That(
                    data[index].x,
                    Is.EqualTo(BackdropMeshFactory.MaterialStone).Or.EqualTo(BackdropMeshFactory.MaterialPale),
                    "Glowing blocks belong to the dungeons and never lie on the surface.");

                // Every corner of a block lies within the crumple of a corner of the lattice
                // of the world: a block is one world cell.
                Vector3Int cell = Vector3Int.RoundToInt(vertex);
                Assert.That(
                    (vertex - cell).magnitude,
                    Is.LessThanOrEqualTo(BackdropMeshFactory.Crumple * 0.5f * 1.74f + 1e-4f),
                    "A corner leaves its place on the lattice no further than the crumple.");
                Assert.That(cell.x, Is.InRange(FirstCell - 1, FirstCell + CellCount));
                Assert.That(cell.z, Is.InRange(0, BackdropSceneLayout.RuinsDepthCells), "The ruins lie behind the cut and within their depth.");
                if (cell.y < 0)
                {
                    hanging++;
                    // The corner belongs to blocks of the front row, the only row that
                    // stands in front of the cut face and may hang below the surface line.
                    Assert.That(cell.z, Is.EqualTo(0).Or.EqualTo(1), "Only a block of the front row may hang below the surface line.");
                    Assert.That(cell.y, Is.GreaterThanOrEqualTo(-BackdropContent.DeepestHang));
                }

                // The heap stays closed: a corner is the same place on every block around it.
                blocks++;
                crumpled += (vertex - cell).magnitude > 0.02f ? 1 : 0;
                if (!corners.TryGetValue(cell, out Vector3 place))
                {
                    corners[cell] = vertex;
                }
                else
                {
                    Assert.That((vertex - place).magnitude, Is.LessThan(1e-4f), "Blocks share the place of a corner of the lattice.");
                }

                // A face carries the place of each corner on it and the texture of its block.
                Vector2 faceUv = faceUvs[index];
                Assert.That(
                    Mathf.Abs(faceUv.x - Mathf.Round(faceUv.x)) + Mathf.Abs(faceUv.y - Mathf.Round(faceUv.y)),
                    Is.LessThan(1e-5f));
                Assert.That(blockTextures[index].z, Is.EqualTo(0f).Or.EqualTo(1f), "A block either has a crack or has none.");
            }

            Assert.That(hanging, Is.GreaterThan(0), "Foundation blocks hang below the surface line.");
            Assert.That(crumpled, Is.GreaterThan(blocks / 20), "The blocks are crumpled: their corners leave the lattice.");

            // The crust is one quad per cell, drawn by the submesh after the blocks.
            Assert.That(crust, Is.EqualTo(CellCount * 4));
            Assert.That(mesh.subMeshCount, Is.EqualTo(2));
            int[] crustTriangles = mesh.GetTriangles(BackdropMeshWriter.Crust);
            Assert.That(crustTriangles, Has.Length.EqualTo(CellCount * 6));
            foreach (int index in crustTriangles)
            {
                Assert.That(data[index].x, Is.EqualTo(BackdropMeshFactory.MaterialCrust));
            }

            foreach (int index in mesh.GetTriangles(BackdropMeshWriter.Surfaces))
            {
                Assert.That(data[index].x, Is.Not.EqualTo(BackdropMeshFactory.MaterialCrust));
            }
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void Ruins_AreTheSameEveryTime_AndDoNotDependOnHowTheWorldIsChunked()
    {
        Mesh narrow = BackdropMeshFactory.BuildRuins(FirstCell, CellCount);
        Mesh repeat = BackdropMeshFactory.BuildRuins(FirstCell, CellCount);
        Mesh wide = BackdropMeshFactory.BuildRuins(FirstCell - CellCount, CellCount * 3);
        try
        {
            Assert.That(narrow.vertices, Is.EqualTo(repeat.vertices));
            // A block belongs to the chunk its cell lies in, and only the blocks next to a
            // border can change its faces: two cells in from them, both meshes agree.
            Assert.That(InteriorVertices(wide), Is.EqualTo(InteriorVertices(narrow)));
        }
        finally
        {
            Object.DestroyImmediate(narrow);
            Object.DestroyImmediate(repeat);
            Object.DestroyImmediate(wide);
        }
    }

    [Test]
    public void RockField_CoversItsWholeStretchOfFloor_AndItsSpiresStandBehindTheRuins()
    {
        Mesh mesh = BackdropRockFieldFactory.BuildRockField(FirstCell, CellCount);
        try
        {
            Vector3[] vertices = mesh.vertices;
            Vector2[] data = mesh.uv;
            Assert.That(vertices.Length, Is.GreaterThan(1000));
            float floorMinX = float.MaxValue;
            float floorMaxX = float.MinValue;
            float floorMinZ = float.MaxValue;
            float floorMaxZ = float.MinValue;
            float spireMinZ = float.MaxValue;
            float spireMaxY = float.MinValue;
            int spireVertices = 0;
            for (int index = 0; index < vertices.Length; index++)
            {
                Vector3 vertex = vertices[index];
                if (Mathf.Abs(data[index].x - BackdropMeshFactory.MaterialGround) < 0.5f)
                {
                    floorMinX = Mathf.Min(floorMinX, vertex.x);
                    floorMaxX = Mathf.Max(floorMaxX, vertex.x);
                    floorMinZ = Mathf.Min(floorMinZ, vertex.z);
                    floorMaxZ = Mathf.Max(floorMaxZ, vertex.z);
                }
                else
                {
                    Assert.That(data[index].x, Is.EqualTo(BackdropMeshFactory.MaterialRock).Within(0.5f));
                    spireVertices++;
                    spireMinZ = Mathf.Min(spireMinZ, vertex.z);
                    spireMaxY = Mathf.Max(spireMaxY, vertex.y);
                }
            }

            Assert.That(floorMinX, Is.EqualTo(FirstCell).Within(1e-3f), "The floor covers the stretch of world.");
            Assert.That(floorMaxX, Is.EqualTo(FirstCell + CellCount).Within(1e-3f));
            Assert.That(floorMinZ, Is.EqualTo(0f).Within(1e-3f), "The floor starts at the cut.");
            Assert.That(floorMaxZ, Is.EqualTo(BackdropSceneLayout.GroundEndDepth).Within(1e-3f));
            Assert.That(spireVertices, Is.GreaterThan(500));
            Assert.That(spireMinZ, Is.GreaterThan(BackdropSceneLayout.RuinsDepthCells), "Spires never stand among the ruins.");
            Assert.That(spireMinZ, Is.LessThan(BackdropSceneLayout.FarEndDepth));
            Assert.That(spireMaxY, Is.GreaterThan(15f), "Spires rise high enough to break the horizon.");
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void Columns_StandInHeapsOfJumbledCubes_AndCloseIntoARaggedEdge()
    {
        int depth = BackdropSceneLayout.RuinsDepthCells;
        int collapsed = 0;
        int tallest = 0;
        int deepest = 0;
        int hanging = 0;
        int front = 0;
        int openGround = 0;
        int frontHeight = 0;
        int frontTallest = 0;
        int jumbled = 0;
        int neighbours = 0;
        var skyline = new int[HalfCells * 2];
        var rows = new int[depth];
        var heights = new int[HalfCells * 2, depth];
        for (int cell = -HalfCells; cell < HalfCells; cell++)
        {
            Assert.That(BackdropContent.ReadColumn(cell, -1), Is.EqualTo(default(BackdropContent.RuinsColumn)), "No block stands in front of the cut.");
            Assert.That(BackdropContent.ReadColumn(cell, depth), Is.EqualTo(default(BackdropContent.RuinsColumn)), "No block stands beyond the depth of the ruins.");
            for (int z = 0; z < depth; z++)
            {
                BackdropContent.RuinsColumn column = BackdropContent.ReadColumn(cell, z);
                heights[cell + HalfCells, z] = column.Height;
                tallest = Mathf.Max(tallest, column.Height);
                skyline[cell + HalfCells] = Mathf.Max(skyline[cell + HalfCells], column.Height);
                rows[z] += column.Height;
                collapsed += column.CollapsedTop ? 1 : 0;
                Assert.That(column.Hang, Is.InRange(0, BackdropContent.DeepestHang));
                Assert.That(
                    column.Hang == 0 || (column.Height > 0 && z < BackdropSceneLayout.CrustSetback),
                    Is.True,
                    "Foundation blocks hang only under a column that stands at the cut.");
                Assert.That(column.Height, Is.InRange(0, BackdropContent.TallestColumn));
                Assert.That(column.IsSolid(-column.Hang - 1), Is.False);
                Assert.That(column.IsSolid(column.Height), Is.False);
                Assert.That(column.IsSolid(column.Height - 1), Is.EqualTo(!column.CollapsedTop && column.Height > 0));
                for (int y = 0; y < column.Height; y++)
                {
                    Assert.That(
                        BackdropContent.BlockMaterial(cell, y, z, y == column.TopIndex),
                        Is.EqualTo(BackdropMeshFactory.MaterialStone).Or.EqualTo(BackdropMeshFactory.MaterialPale));
                }

                if (z != 0)
                {
                    continue;
                }

                front++;
                frontHeight += column.Height;
                frontTallest = Mathf.Max(frontTallest, column.Height);
                openGround += column.Height == 0 ? 1 : 0;
                deepest = Mathf.Max(deepest, column.Hang);
                hanging += column.Hang > 0 ? 1 : 0;
                for (int y = -column.Hang; y < 0; y++)
                {
                    Assert.That(column.IsSolid(y), Is.True, "Every foundation block of a column is solid.");
                    Assert.That(
                        BackdropContent.BlockMaterial(cell, y, z, isTop: false),
                        Is.EqualTo(BackdropMeshFactory.MaterialStone), "Foundation blocks are stone.");
                }
            }
        }

        Assert.That(front, Is.GreaterThan(HalfCells), "The cut is sampled over the whole stretch of the world.");
        Assert.That(tallest, Is.InRange(BackdropContent.HighestHeap + 2, BackdropContent.TallestColumn));
        Assert.That(collapsed, Is.GreaterThan(0));
        Assert.That(deepest, Is.EqualTo(BackdropContent.DeepestHang), "Some clusters hang as deep as the crust allows.");

        // The crust closes along the cut and hangs over most of it: the heaps pass into the
        // 2D world over rubble, never over open ground. The rubble at the cut itself stays
        // low: two to four blocks over most of the width.
        Assert.That(openGround, Is.EqualTo(0));
        Assert.That((float)hanging / front, Is.InRange(0.6, 0.85));
        Assert.That((float)frontHeight / front, Is.InRange(2f, 4f));
        Assert.That(frontTallest, Is.LessThanOrEqualTo(BackdropContent.HighestHeap));

        // The heaps keep a jagged skyline of jumbled cubes: low between them, five to nine
        // blocks over most of the width, and towers above. They climb from the cut, hold
        // over five rows of depth and fall away behind.
        Assert.That(skyline.Min(), Is.InRange(2, 4));
        Assert.That(skyline.Average(), Is.InRange(5f, 8f));
        Assert.That(skyline.Count(height => height <= 5), Is.InRange(60, 200));
        Assert.That(skyline.Count(height => height >= 9), Is.InRange(30, 120));
        Assert.That(rows[5], Is.GreaterThan(rows[1] + 400), "The heaps stand above the rubble next to the cut, on average.");
        Assert.That(rows[1], Is.GreaterThan(rows[0]), "The heaps climb from the cut.");
        Assert.That(rows[5], Is.GreaterThan(rows[9]), "The heaps fall away behind their crests.");

        // The cubes stand each at a height of its own: neighbours differ by a block or two
        // over most of the heaps, so no course of tops runs on along them.
        for (int cell = -HalfCells; cell < HalfCells - 1; cell++)
        {
            for (int z = 0; z < HeapRows; z++)
            {
                int left = heights[cell + HalfCells, z];
                int right = heights[cell + HalfCells + 1, z];
                int ahead = heights[cell + HalfCells, Mathf.Min(z + 1, depth - 1)];
                if (left <= 0 || right <= 0 || ahead <= 0)
                {
                    continue;
                }

                neighbours++;
                jumbled += Mathf.Abs(left - right) >= 1 ? 1 : 0;
                jumbled += Mathf.Abs(left - ahead) >= 1 ? 1 : 0;
                neighbours++;
            }
        }

        Assert.That((float)jumbled / neighbours, Is.InRange(0.6, 0.95), "Most neighbouring cubes stand at different heights.");
    }

    [Test]
    public void Stone_BreaksFromSootIntoBone_SoAHeapOfBlocksReadsBlockByBlock()
    {
        Color[] tones = BackdropMeshFactory.StoneAlbedos;
        float[] shares = BackdropMeshFactory.StoneShares;
        Assert.That(tones.Length, Is.GreaterThanOrEqualTo(6));
        Assert.That(shares.Length, Is.EqualTo(tones.Length));
        Assert.That(shares.Sum(), Is.EqualTo(1f).Within(1e-4f));
        for (int tone = 1; tone < tones.Length; tone++)
        {
            Assert.That(
                Luminance(tones[tone]),
                Is.GreaterThanOrEqualTo(Luminance(tones[tone - 1]) * 1.5f),
                "Every tone keeps apart from the darker one next to it.");
        }

        Assert.That(Luminance(tones[^1]) / Luminance(tones[0]), Is.GreaterThanOrEqualTo(12f));
        Assert.That(tones.Any(tone => tone.b >= tone.r * 0.6f), Is.True, "Some of the stone is grey.");
        Assert.That(
            tones.Any(tone => tone.b <= tone.r * 0.35f && tone.r >= 0.02f),
            Is.True,
            "Some of the stone is warm brown.");

        var counts = new int[tones.Length];
        int total = 0;
        for (int x = -128; x < 128; x++)
        {
            for (int y = 0; y < 7; y++)
            {
                for (int z = 0; z < 8; z++)
                {
                    int tone = Array.IndexOf(tones, BackdropMeshFactory.StoneAlbedo(x, y, z));
                    Assert.That(tone, Is.GreaterThanOrEqualTo(0), "A block takes one of the tones of the stone.");
                    counts[tone]++;
                    total++;
                }
            }
        }

        for (int tone = 0; tone < tones.Length; tone++)
        {
            Assert.That((float)counts[tone] / total, Is.EqualTo(shares[tone]).Within(0.02));
        }
    }

    [Test]
    public void FillLight_ComesFromAboveAndTheSideOfTheViewer_SoTopsCatchItAndFrontsStayInShade()
    {
        Vector4 fill = BackdropSceneLayout.FillLight;
        var towards = new Vector3(fill.x, fill.y, fill.z);
        Assert.That(towards.magnitude, Is.EqualTo(1f).Within(1e-4f));
        Assert.That(fill.w, Is.GreaterThan(0f));
        Assert.That(fill.z, Is.LessThan(-0.15f), "The fill comes from the side of the viewer, not from behind the ruins.");
        Assert.That(fill.x, Is.LessThan(0f), "It leans to the left.");
        Assert.That(Vector3.Dot(Vector3.back, towards), Is.GreaterThan(0.15f), "Front faces catch a little of the fill.");
        Assert.That(Vector3.Dot(Vector3.up, towards), Is.GreaterThan(0.9f), "It comes mostly from above, so the tops catch it.");
        Assert.That(Vector3.Dot(Vector3.right, towards), Is.LessThanOrEqualTo(0f), "The right-hand sides stay in shade.");
    }

    private static float Luminance(Color color) => 0.2126f * color.r + 0.7152f * color.g + 0.0722f * color.b;

    private static Vector3[] InteriorVertices(Mesh mesh)
    {
        return mesh.vertices
            .Where(vertex => vertex.x > FirstCell + 2 && vertex.x < FirstCell + CellCount - 2)
            .Select(vertex => new Vector3(
                Mathf.Round(vertex.x * 10000f) / 10000f,
                Mathf.Round(vertex.y * 10000f) / 10000f,
                Mathf.Round(vertex.z * 10000f) / 10000f))
            .OrderBy(vertex => vertex.x).ThenBy(vertex => vertex.y).ThenBy(vertex => vertex.z)
            .ToArray();
    }
}
