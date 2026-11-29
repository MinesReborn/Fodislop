#nullable enable

using System.Collections.Generic;
using Kern.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.Game.Entities.Buildings.Placement
{
    /// <summary>
    /// Клеточный фолбэк превью установки (легаси-стиль): полупрозрачные зелёные
    /// квадраты в центрах клеток футпринта. Пока для здания не положен
    /// спрайт-голограмма на сервер, превью рисуется клетками.
    /// Один общий меш перерисовывается при смене клетки якоря.
    /// </summary>
    public sealed class HologramCellFallbackView : MonoBehaviour
    {
        private const float CellHalfSize = 0.5f;

        private Mesh? _mesh;
        private MeshRenderer? _renderer;
        private Material? _material;
        private readonly List<Vector3> _vertices = new();
        private readonly List<int> _triangles = new();

        public void EnsureView()
        {
            if (_mesh != null)
            {
                return;
            }

            MeshFilter filter = gameObject.AddComponent<MeshFilter>();
            _mesh = new Mesh
            {
                name = "HologramCellFallback",
            };
            _mesh.MarkDynamic();
            filter.sharedMesh = _mesh;

            _renderer = gameObject.AddComponent<MeshRenderer>();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _material = new Material(shader)
                {
                    color = PlacementHologramCatalog.CellFallbackColor,
                };
                _renderer.sharedMaterial = _material;
            }

            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.sortingOrder = RenderingConstants.HOLOGRAM_FILL_SORTING_ORDER;
            gameObject.SetActive(false);
        }

        public void Show(IReadOnlyList<Vector3> cellCenters)
        {
            EnsureView();
            if (_mesh == null)
            {
                return;
            }

            _vertices.Clear();
            _triangles.Clear();
            foreach (Vector3 center in cellCenters)
            {
                int baseIndex = _vertices.Count;
                _vertices.Add(new Vector3(center.x - CellHalfSize, center.y - CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x + CellHalfSize, center.y - CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x + CellHalfSize, center.y + CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x - CellHalfSize, center.y + CellHalfSize, center.z));
                _triangles.Add(baseIndex);
                _triangles.Add(baseIndex + 1);
                _triangles.Add(baseIndex + 2);
                _triangles.Add(baseIndex);
                _triangles.Add(baseIndex + 2);
                _triangles.Add(baseIndex + 3);
            }

            if (_vertices.Count == 0)
            {
                Hide();
                return;
            }

            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetTriangles(_triangles, 0);

            // Границы считаем сами: после Clear пустой bounds отсечёт меш.
            Bounds bounds = new(_vertices[0], Vector3.zero);
            for (int i = 1; i < _vertices.Count; i++)
            {
                bounds.Encapsulate(_vertices[i]);
            }

            bounds.Expand(1f);
            _mesh.bounds = bounds;

            gameObject.SetActive(true);
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }
    }
}
