#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.World;

/// <summary>
/// Writes the meshes of the backdrop: quads whose corners each carry their light and their
/// data, in draw groups of their own. The ruins, the rock field and the crust share it.
/// </summary>
internal sealed class BackdropMeshWriter
{
    /// <summary>Draw group of everything opaque: blocks, lamps, rocks and floor.</summary>
    public const int Surfaces = 0;

    /// <summary>Draw group of the crust under the ruins, drawn after the surfaces.</summary>
    public const int Crust = 1;

    private readonly List<Vector3> _vertices = new();
    private readonly List<Vector3> _normals = new();
    private readonly List<Color32> _colors = new();
    private readonly List<Vector2> _data = new();
    private readonly List<Vector2> _faceUvs = new();
    private readonly List<Vector3> _blocks = new();
    private readonly List<int>[] _triangles = { new(), new() };
    private Vector3 _minimum = new(float.MaxValue, float.MaxValue, float.MaxValue);
    private Vector3 _maximum = new(float.MinValue, float.MinValue, float.MinValue);

    /// <summary>Quad a, b, c, d around its perimeter; a and c may coincide for a triangle.</summary>
    public void AddFace(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        Color albedo,
        int material,
        float ambient)
    {
        AddFace(
            a, b, c, d, normal, albedo, material,
            stackalloc float[] { ambient, ambient, ambient, ambient },
            default, default, default, Surfaces);
    }

    public void AddFace(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        Color albedo,
        int material,
        ReadOnlySpan<float> ambient)
    {
        AddFace(a, b, c, d, normal, albedo, material, ambient, default, default, default, Surfaces);
    }

    /// <summary>
    /// Quad a, b, c, d around its perimeter; a and c may coincide for a triangle. Every
    /// corner carries its occlusion in `ambient`. `faceUv` runs from 0 to 1 over the face
    /// and `block` is a value of the block the face belongs to, the same on every corner;
    /// a face that carries none gets zeros. `detail` takes the place of the detail seed of
    /// a surface, and `group` is the draw group the face goes to.
    /// </summary>
    public void AddFace(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        Color albedo,
        int material,
        ReadOnlySpan<float> ambient,
        ReadOnlySpan<Vector2> faceUv,
        ReadOnlySpan<Vector3> block,
        ReadOnlySpan<float> detail,
        int group)
    {
        int first = Push(a, normal, albedo, material, ambient[0], At(faceUv, 0), At(block, 0), Seed(a, detail, 0));
        Push(b, normal, albedo, material, ambient[1], At(faceUv, 1), At(block, 1), Seed(b, detail, 1));
        Push(c, normal, albedo, material, ambient[2], At(faceUv, 2), At(block, 2), Seed(c, detail, 2));
        if ((a - c).sqrMagnitude > 1e-10f)
        {
            Push(d, normal, albedo, material, ambient[3], At(faceUv, 3), At(block, 3), Seed(d, detail, 3));
            _triangles[group].Add(first);
            _triangles[group].Add(first + 1);
            _triangles[group].Add(first + 2);
            _triangles[group].Add(first);
            _triangles[group].Add(first + 2);
            _triangles[group].Add(first + 3);
        }
        else
        {
            _triangles[group].Add(first);
            _triangles[group].Add(first + 1);
            _triangles[group].Add(first + 2);
        }
    }

    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh
        {
            name = name,
            hideFlags = HideFlags.DontSave,
            indexFormat = _vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
        };
        mesh.SetVertices(_vertices);
        mesh.SetNormals(_normals);
        mesh.SetColors(_colors);
        mesh.SetUVs(0, _data);
        mesh.SetUVs(1, _faceUvs);
        mesh.SetUVs(2, _blocks);
        mesh.SetTriangles(_triangles[Surfaces], Surfaces, false);
        if (_triangles[Crust].Count > 0)
        {
            mesh.subMeshCount = Crust + 1;
            mesh.SetTriangles(_triangles[Crust], Crust, false);
        }

        Vector3 size = _maximum - _minimum;
        mesh.bounds = new Bounds(
            (_minimum + _maximum) * 0.5f,
            new Vector3(Mathf.Max(size.x, 1f), Mathf.Max(size.y, 1f), Mathf.Max(size.z, 1f)));
        return mesh;
    }

    // The detail seed of a surface vertex follows its position, so the detail of one
    // material runs on from face to face.
    private static float Detail(Vector3 position) =>
        position.x * 0.37f + position.y * 0.11f + position.z * 0.53f;

    private static float Seed(Vector3 position, ReadOnlySpan<float> detail, int corner) =>
        detail.IsEmpty ? Detail(position) : detail[corner];

    private static Vector2 At(ReadOnlySpan<Vector2> values, int corner) =>
        values.IsEmpty ? Vector2.zero : values[corner];

    private static Vector3 At(ReadOnlySpan<Vector3> values, int corner) =>
        values.IsEmpty ? Vector3.zero : values[corner];

    private int Push(
        Vector3 position,
        Vector3 normal,
        Color albedo,
        int material,
        float ambient,
        Vector2 faceUv,
        Vector3 block,
        float seed)
    {
        _vertices.Add(position);
        _normals.Add(normal);
        Color32 tint = albedo;
        tint.a = (byte)Mathf.RoundToInt(Mathf.Clamp01(ambient) * 255f);
        _colors.Add(tint);
        _data.Add(new Vector2(material, seed));
        _faceUvs.Add(faceUv);
        _blocks.Add(block);
        _minimum = Vector3.Min(_minimum, position);
        _maximum = Vector3.Max(_maximum, position);
        return _vertices.Count - 1;
    }
}
