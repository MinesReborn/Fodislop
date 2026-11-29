#nullable enable

using Kern.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.Game.Entities.Buildings.Placement
{
    /// <summary>
    /// Круг радиуса в мире (бомбы, пушка): полупрозрачная заливка-веер плюс
    /// яркое кольцо-граница. Все вершины в мировых координатах с тем же Z,
    /// что и у остального превью, — над клетками.
    /// </summary>
    public sealed class HologramRadiusCircleView : MonoBehaviour
    {
        private const int RingSegments = 64;

        private static readonly int[] FillTriangles = BuildFillTriangles();

        private Mesh? _fillMesh;
        private MeshRenderer? _fillRenderer;
        private Material? _fillMaterial;
        private LineRenderer? _ring;
        private Material? _ringMaterial;
        private readonly Vector3[] _fillVertices = new Vector3[RingSegments + 1];
        private readonly Vector3[] _ringPositions = new Vector3[RingSegments];

        private static int[] BuildFillTriangles()
        {
            int[] triangles = new int[RingSegments * 3];
            for (int i = 0; i < RingSegments; i++)
            {
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = 1 + i;
                triangles[i * 3 + 2] = 1 + ((i + 1) % RingSegments);
            }

            return triangles;
        }

        public void EnsureView()
        {
            if (_fillRenderer != null)
            {
                return;
            }

            Shader shader = Shader.Find("Sprites/Default");

            MeshFilter filter = gameObject.AddComponent<MeshFilter>();
            _fillMesh = new Mesh
            {
                name = "HologramRadiusFill",
            };
            _fillMesh.MarkDynamic();
            filter.sharedMesh = _fillMesh;

            _fillRenderer = gameObject.AddComponent<MeshRenderer>();
            if (shader != null)
            {
                _fillMaterial = new Material(shader)
                {
                    color = PlacementHologramCatalog.FillColor,
                };
                _fillRenderer.sharedMaterial = _fillMaterial;
            }

            _fillRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _fillRenderer.receiveShadows = false;
            _fillRenderer.sortingOrder = RenderingConstants.HOLOGRAM_FILL_SORTING_ORDER;

            _ring = gameObject.AddComponent<LineRenderer>();
            _ring.useWorldSpace = true;
            _ring.loop = true;
            _ring.positionCount = RingSegments;
            _ring.startWidth = _ring.endWidth = PlacementHologramCatalog.RingWidthUnits;
            _ring.numCornerVertices = 0;
            _ring.numCapVertices = 0;
            _ring.textureMode = LineTextureMode.Stretch;
            _ring.sortingOrder = RenderingConstants.HOLOGRAM_RING_SORTING_ORDER;
            if (shader != null)
            {
                _ringMaterial = new Material(shader)
                {
                    color = PlacementHologramCatalog.RingColor,
                };
                _ring.material = _ringMaterial;
            }

            _ring.startColor = PlacementHologramCatalog.RingColor;
            _ring.endColor = PlacementHologramCatalog.RingColor;

            gameObject.SetActive(false);
        }

        public void Show(Vector3 center, float radiusUnits)
        {
            EnsureView();
            if (_fillMesh == null || _ring == null)
            {
                return;
            }

            _fillVertices[0] = center;
            _ringPositions[0] = center + new Vector3(radiusUnits, 0f, 0f);
            for (int i = 0; i < RingSegments; i++)
            {
                float angle = (float)i / RingSegments * Mathf.PI * 2f;
                Vector3 offset = new(Mathf.Cos(angle) * radiusUnits, Mathf.Sin(angle) * radiusUnits, 0f);
                _fillVertices[1 + i] = center + offset;
                _ringPositions[i] = center + offset;
            }

            _fillMesh.Clear();
            _fillMesh.vertices = _fillVertices;
            _fillMesh.triangles = FillTriangles;
            Bounds bounds = new(center, new Vector3(radiusUnits * 2f, radiusUnits * 2f, 1f));
            bounds.Expand(1f);
            _fillMesh.bounds = bounds;
            _ring.SetPositions(_ringPositions);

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
            if (_fillMesh != null)
            {
                Destroy(_fillMesh);
            }

            if (_fillMaterial != null)
            {
                Destroy(_fillMaterial);
            }

            if (_ringMaterial != null)
            {
                Destroy(_ringMaterial);
            }
        }
    }
}
