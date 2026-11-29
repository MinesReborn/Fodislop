#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Lifecycle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Kern.World;

/// <summary>
/// The 3D backdrop behind the 2D world. A perspective camera renders the wasteland into a
/// colour target that the horizon quad prints. The camera mirrors the gameplay camera, so
/// the scene never moves relative to the world, and its geometry is streamed in chunks
/// around the camera.
/// </summary>
internal sealed class SurfaceBackdropScene : IDisposable
{
    private const int ChunksPerFrame = 3;
    private const float StreamingMargin = 1.08f;
    private const float RockMargin = 60f;
    private const float FirstCameraMargin = 100f;

    private static readonly int s_noiseId = Shader.PropertyToID("_BackdropNoise");
    private static readonly int s_skyId = Shader.PropertyToID("_BackdropSky");
    private static readonly int s_groundId = Shader.PropertyToID("_BackdropGround");
    private static readonly int s_keyLightId = Shader.PropertyToID("_BackdropKeyLight");
    private static readonly int s_fillLightId = Shader.PropertyToID("_BackdropFillLight");
    private static readonly int s_sunDiscId = Shader.PropertyToID("_BackdropSunDisc");

    private readonly ISceneObjectFactory _sceneObjects;
    private readonly Dictionary<int, GameObject> _ruinChunks = new();
    private readonly Dictionary<int, GameObject> _rockChunks = new();
    private readonly List<int> _ruinQueue = new();
    private readonly List<int> _rockQueue = new();
    private readonly int[] _range = { int.MinValue, int.MinValue, int.MinValue, int.MinValue };
    private GameObject _root = null!;
    private Camera _camera = null!;
    private RenderTexture? _target;
    private Material? _surfaceMaterial;
    private Material? _crustMaterial;
    private Material? _skyMaterial;
    private Material[] _materials = Array.Empty<Material>();
    private Texture2D? _noise;
    private float _surfaceY = float.NaN;
    private int _targetWidth;
    private int _targetHeight;

    public SurfaceBackdropScene(ISceneObjectFactory sceneObjects)
    {
        _sceneObjects = sceneObjects;
    }

    /// <summary>Colour target of the last frame in scene-linear HDR light; transparent below the cut.</summary>
    public Texture Target => _target ?? throw new InvalidOperationException(
        "The backdrop target exists only after the first SurfaceBackdropScene.Tick.");

    public void Initialize(Transform owner, Camera gameplayCamera, Texture sky)
    {
        _root = _sceneObjects.Create("SurfaceBackdrop");
        _root.transform.SetParent(owner, false);
        _noise = BackdropNoiseTexture.Create();
        _surfaceMaterial = CreateMaterial(ShaderNames.BackdropSurface, "SurfaceBackdrop Surface");
        _crustMaterial = CreateMaterial(ShaderNames.BackdropCrust, "SurfaceBackdrop Crust");
        _skyMaterial = CreateMaterial(ShaderNames.BackdropSky, "SurfaceBackdrop Sky");
        _skyMaterial.SetTexture(s_skyId, sky);
        _materials = new[] { _surfaceMaterial, _crustMaterial, _skyMaterial };
        foreach (Material material in _materials)
        {
            material.SetVector(s_keyLightId, KeyLight);
            material.SetVector(s_fillLightId, BackdropSceneLayout.FillLight);
            material.SetVector(s_sunDiscId, SunDisc);
        }

        GameObject cameraObject = _sceneObjects.Create("SurfaceBackdrop Camera");
        cameraObject.transform.SetParent(_root.transform, false);
        _camera = cameraObject.AddComponent<Camera>();
        _camera.orthographic = false;
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = Color.clear;
        _camera.nearClipPlane = 0.5f;
        _camera.farClipPlane = 6000f;
        _camera.allowMSAA = false;
        _camera.allowHDR = true;
        _camera.depth = gameplayCamera.depth - FirstCameraMargin;
        UniversalAdditionalCameraData cameraData = _camera.GetUniversalAdditionalCameraData();
        cameraData.renderType = CameraRenderType.Base;
        cameraData.renderPostProcessing = false;
        cameraData.renderShadows = false;
        cameraData.requiresColorOption = CameraOverrideOption.Off;
        cameraData.requiresDepthOption = CameraOverrideOption.Off;
        cameraData.volumeLayerMask = 0;
        cameraData.antialiasing = AntialiasingMode.None;

        GameObject dome = CreateObject("SurfaceBackdrop Sky", _camera.transform);
        dome.AddComponent<MeshFilter>().sharedMesh = BackdropMeshFactory.BuildSkyDome();
        MeshRenderer domeRenderer = dome.AddComponent<MeshRenderer>();
        domeRenderer.sharedMaterial = _skyMaterial;
        domeRenderer.sortingOrder = -100;
    }

    /// <summary>Mirrors the gameplay camera for this frame and returns the colour target.</summary>
    public Texture Tick(Camera gameplayCamera, float surfaceY)
    {
        Vector3 position = gameplayCamera.transform.position;
        BackdropCameraPose pose = BackdropCameraPose.Compute(
            position.x,
            position.y - surfaceY,
            gameplayCamera.orthographicSize);
        Transform cameraTransform = _camera.transform;
        cameraTransform.localPosition = pose.Eye;
        cameraTransform.localRotation = pose.Rotation;
        _camera.fieldOfView = pose.VerticalFieldOfView;
        _camera.aspect = gameplayCamera.aspect;
        _root.transform.localPosition = new Vector3(0f, surfaceY, BackdropSceneLayout.FrontDepth);
        if (surfaceY != _surfaceY)
        {
            _surfaceY = surfaceY;
            Vector4 ground = new(0f, surfaceY, BackdropSceneLayout.FrontDepth, 0f);
            foreach (Material material in _materials)
            {
                material.SetVector(s_groundId, ground);
            }
        }

        EnsureTarget(gameplayCamera.pixelWidth, gameplayCamera.pixelHeight);
        Stream(pose, gameplayCamera.orthographicSize, position.x);
        return _target!;
    }

    public void Dispose()
    {
        ReleaseChunks(_ruinChunks);
        ReleaseChunks(_rockChunks);
        _ruinQueue.Clear();
        _rockQueue.Clear();
        if (_target != null)
        {
            _camera.targetTexture = null;
            _target.Release();
            SurfaceResourceLifetime.DestroyOwned(_target);
            _target = null;
        }

        foreach (Material material in _materials)
        {
            SurfaceResourceLifetime.DestroyOwned(material);
        }

        _materials = Array.Empty<Material>();
        _surfaceMaterial = null;
        _crustMaterial = null;
        _skyMaterial = null;
        SurfaceResourceLifetime.DestroyOwned(_noise);
        _noise = null;
        if (_root != null)
        {
            DestroyOwnedHierarchy(_root);
            _root = null!;
        }

        _camera = null!;
    }

    private Material CreateMaterial(string shaderName, string materialName)
    {
        Shader shader = Shader.Find(shaderName)
            ?? throw new InvalidOperationException($"Required backdrop shader '{shaderName}' is missing.");
        var material = new Material(shader)
        {
            name = materialName,
            hideFlags = HideFlags.DontSave,
        };
        material.SetTexture(s_noiseId, _noise);
        return material;
    }

    private void EnsureTarget(int width, int height)
    {
        width = Math.Max(width, 1);
        height = Math.Max(height, 1);
        if (_target != null && _target.IsCreated() && _targetWidth == width && _targetHeight == height)
        {
            return;
        }

        if (_target != null)
        {
            _camera.targetTexture = null;
            _target.Release();
            SurfaceResourceLifetime.DestroyOwned(_target);
        }

        // Half float keeps the radiance of the sun and the lamps above paper white for the bloom.
        _target = new RenderTexture(
            width,
            height,
            24,
            RenderTextureFormat.ARGBHalf,
            RenderTextureReadWrite.Linear)
        {
            name = "SurfaceBackdrop Target",
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            antiAliasing = 1,
            useMipMap = false,
            autoGenerateMips = false,
        };
        if (!_target.Create())
        {
            throw new InvalidOperationException("The backdrop colour target could not be created.");
        }

        _targetWidth = width;
        _targetHeight = height;
        _camera.targetTexture = _target;
    }

    private void Stream(in BackdropCameraPose pose, float orthographicSize, float cameraX)
    {
        float aspect = _camera.aspect;
        float ruinsReach = pose.VisibleHalfWidth(aspect, orthographicSize, BackdropSceneLayout.RuinsDepthCells)
            * StreamingMargin + 1f;
        float rocksReach = pose.VisibleHalfWidth(aspect, orthographicSize, BackdropSceneLayout.FarEndDepth)
            * StreamingMargin + RockMargin;
        int ruinsWidth = BackdropSceneLayout.RuinsChunkCells;
        float rocksWidth = BackdropSceneLayout.FarChunkCells;
        int firstRuins = Mathf.FloorToInt((cameraX - ruinsReach) / ruinsWidth);
        int lastRuins = Mathf.CeilToInt((cameraX + ruinsReach) / ruinsWidth);
        int firstRocks = Mathf.FloorToInt((cameraX - rocksReach) / rocksWidth);
        int lastRocks = Mathf.CeilToInt((cameraX + rocksReach) / rocksWidth);
        if (firstRuins != _range[0] || lastRuins != _range[1] || firstRocks != _range[2] || lastRocks != _range[3])
        {
            _range[0] = firstRuins;
            _range[1] = lastRuins;
            _range[2] = firstRocks;
            _range[3] = lastRocks;
            QueueChunks(_ruinChunks, _ruinQueue, firstRuins, lastRuins, ruinsWidth, cameraX);
            QueueChunks(_rockChunks, _rockQueue, firstRocks, lastRocks, rocksWidth, cameraX);
            DropChunks(_ruinChunks, firstRuins, lastRuins);
            DropChunks(_rockChunks, firstRocks, lastRocks);
        }

        BuildQueued();
    }

    private static void QueueChunks(
        Dictionary<int, GameObject> chunks,
        List<int> queue,
        int first,
        int last,
        float width,
        float cameraX)
    {
        queue.Clear();
        for (int index = first; index <= last; index++)
        {
            if (!chunks.ContainsKey(index))
            {
                queue.Add(index);
            }
        }

        // Farthest chunk first in the list: the builder takes from the end, so the middle
        // of the frame is complete before the edges fill in.
        queue.Sort((left, right) => ChunkDistance(right, width, cameraX).CompareTo(ChunkDistance(left, width, cameraX)));
    }

    private static float ChunkDistance(int index, float width, float cameraX) =>
        Mathf.Abs((index + 0.5f) * width - cameraX);

    private static void DropChunks(Dictionary<int, GameObject> chunks, int first, int last)
    {
        if (chunks.Count == 0)
        {
            return;
        }

        List<int> dropped = new();
        foreach (int index in chunks.Keys)
        {
            if (index < first - 1 || index > last + 1)
            {
                dropped.Add(index);
            }
        }

        foreach (int index in dropped)
        {
            DestroyChunk(chunks[index]);
            chunks.Remove(index);
        }
    }

    /// <summary>Builds the queued chunks, at most <see cref="ChunksPerFrame"/> per call.</summary>
    private void BuildQueued()
    {
        for (int built = 0; built < ChunksPerFrame && (_ruinQueue.Count > 0 || _rockQueue.Count > 0); built++)
        {
            if (_ruinQueue.Count > 0)
            {
                int index = _ruinQueue[^1];
                _ruinQueue.RemoveAt(_ruinQueue.Count - 1);
                if (!_ruinChunks.ContainsKey(index))
                {
                    _ruinChunks.Add(index, CreateChunk(
                        $"SurfaceBackdrop Ruins {index}",
                        BackdropMeshFactory.BuildRuins(index * BackdropSceneLayout.RuinsChunkCells, BackdropSceneLayout.RuinsChunkCells),
                        _crustMaterial));
                }
            }
            else
            {
                int index = _rockQueue[^1];
                _rockQueue.RemoveAt(_rockQueue.Count - 1);
                if (!_rockChunks.ContainsKey(index))
                {
                    int cells = (int)BackdropSceneLayout.FarChunkCells;
                    _rockChunks.Add(index, CreateChunk(
                        $"SurfaceBackdrop Rock Field {index}",
                        BackdropRockFieldFactory.BuildRockField(index * cells, cells)));
                }
            }
        }
    }

    /// <summary>
    /// Chunk of the backdrop. `crust` draws the second submesh of the mesh, the cut face of
    /// the ground, when the mesh carries one.
    /// </summary>
    private GameObject CreateChunk(string name, Mesh mesh, Material? crust = null)
    {
        GameObject chunk = CreateObject(name, _root.transform);
        chunk.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = chunk.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = crust != null
            ? new[] { _surfaceMaterial!, crust }
            : new[] { _surfaceMaterial! };
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return chunk;
    }

    private GameObject CreateObject(string name, Transform parent)
    {
        GameObject created = _sceneObjects.Create(name);
        created.transform.SetParent(parent, false);
        return created;
    }

    private static void DestroyChunk(GameObject chunk)
    {
        MeshFilter? filter = chunk.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null)
        {
            SurfaceResourceLifetime.DestroyOwned(filter.sharedMesh);
            filter.sharedMesh = null;
        }

        SurfaceResourceLifetime.DestroyOwned(chunk);
    }

    private static void ReleaseChunks(Dictionary<int, GameObject> chunks)
    {
        foreach (GameObject chunk in chunks.Values)
        {
            DestroyChunk(chunk);
        }

        chunks.Clear();
    }

    private static void DestroyOwnedHierarchy(GameObject root)
    {
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh != null)
            {
                SurfaceResourceLifetime.DestroyOwned(filter.sharedMesh);
                filter.sharedMesh = null;
            }
        }

        SurfaceResourceLifetime.DestroyOwned(root);
    }

    private static Vector4 KeyLight
    {
        get
        {
            float elevation = BackdropSceneLayout.KeyLightElevationDegrees * Mathf.Deg2Rad;
            float azimuth = BackdropSceneLayout.SunDiscAzimuthDegrees * Mathf.Deg2Rad;
            return new Vector4(
                Mathf.Sin(azimuth) * Mathf.Cos(elevation),
                Mathf.Sin(elevation),
                Mathf.Cos(azimuth) * Mathf.Cos(elevation),
                BackdropSceneLayout.KeyLightStrength);
        }
    }

    private static Vector4 SunDisc
    {
        get
        {
            float elevation = BackdropSceneLayout.SunDiscElevationDegrees * Mathf.Deg2Rad;
            float azimuth = BackdropSceneLayout.SunDiscAzimuthDegrees * Mathf.Deg2Rad;
            return new Vector4(
                Mathf.Sin(azimuth) * Mathf.Cos(elevation),
                Mathf.Sin(elevation),
                Mathf.Cos(azimuth) * Mathf.Cos(elevation),
                Mathf.Cos(BackdropSceneLayout.SunDiscRadiusDegrees * Mathf.Deg2Rad));
        }
    }
}
