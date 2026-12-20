#nullable enable

using System.Collections.Generic;
using Kern.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.Game.Entities.Buildings.Placement
{
    /// <summary>
    /// Радиус в мире (бомбы, пушка): клеточная заливка — квадраты точно в тех
    /// клетках, которые затронет предмет (предикат — целые
    /// dx²+dy² ≤ radius², как и на сервере), плюс обводка — рёбра по границам
    /// между закрашенной и пустой клеткой, повторяющие пиксельный контур заливки.
    /// Заливка и обводка — два сабмеша одного меша с двумя материалами (Unity
    /// допускает только один MeshFilter на объекте). Данные клеток приходят в
    /// мировых координатах, но вершины пишутся в локальном пространстве объекта
    /// (InverseTransformPoint): меш рендерится в локальных координатах, и без
    /// перевода вершины объекта под трансформом здания сдвигались бы на его
    /// позицию. У голограммы (корень визуальных эффектов) перевод тождественен.
    /// Меш перерисывается при смене якорной клетки.
    /// </summary>
    public sealed class HologramRadiusView : MonoBehaviour
    {
        private const float CellHalfSize = 0.5f;
        private const int FillSubmesh = 0;
        private const int OutlineSubmesh = 1;

        private Mesh? _mesh;
        private MeshRenderer? _renderer;
        private Material? _fillMaterial;
        private Material? _outlineMaterial;

        // Презентация настраивается до Show (ConfigurePresentation): размещённая
        // пушка использует этот же view как контур радиуса — без заливки, голубым.
        private bool _fillEnabled = true;
        private Color _fillColor = PlacementHologramCatalog.FillColor;
        private Color _outlineColor = PlacementHologramCatalog.OutlineColor;
        private readonly HashSet<Vector2Int> _filledCells = new();
        private readonly List<Vector3> _vertices = new();
        private readonly List<int> _fillTriangles = new();
        private readonly List<int> _outlineTriangles = new();

        public void EnsureView()
        {
            if (_renderer != null)
            {
                return;
            }

            MeshFilter filter = gameObject.AddComponent<MeshFilter>();
            _mesh = new Mesh
            {
                name = "HologramRadius",
            };
            _mesh.MarkDynamic();
            filter.sharedMesh = _mesh;

            _renderer = gameObject.AddComponent<MeshRenderer>();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _fillMaterial = new Material(shader)
                {
                    color = _fillColor,
                };
                _outlineMaterial = new Material(shader)
                {
                    color = _outlineColor,
                };
                _renderer.sharedMaterials = new Material[] { _fillMaterial, _outlineMaterial };
            }

            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.sortingOrder = RenderingConstants.HOLOGRAM_FILL_SORTING_ORDER;

            gameObject.SetActive(false);
        }

        /// <summary>Презентация до Show: включить/убрать клеточную заливку и
        /// перекрасить обводку. Вызывается до первого Show; Show перестраивает
        /// меш с учётом режима. Живой материал обновляется сразу.</summary>
        public void ConfigurePresentation(bool fillEnabled, Color outlineColor)
        {
            _fillEnabled = fillEnabled;
            _outlineColor = outlineColor;
            if (_outlineMaterial != null)
            {
                _outlineMaterial.color = outlineColor;
            }
        }

        public void Show(IReadOnlyList<Vector2Int> cells, int worldWidth, int worldHeight, float z)
        {
            EnsureView();
            if (_mesh == null)
            {
                return;
            }

            _filledCells.Clear();
            // Вершины тоже обнуляются: Show вызывается повторно (смена предмета
            // в голограмме), и без очистки список рос, раздувая bounds меша.
            _vertices.Clear();
            foreach (Vector2Int cell in cells)
            {
                _filledCells.Add(cell);
            }

            if (_fillEnabled)
            {
                BuildFill(cells, worldHeight, z);
            }
            else
            {
                // Заливка не строится — индексы прошлого меша не должны уехать
                // в сабмеш: иначе при переключаемом режиме заливка попадает в обводку.
                _fillTriangles.Clear();
            }

            BuildOutline(cells, worldWidth, worldHeight, z);
            if (_vertices.Count == 0)
            {
                Hide();
                return;
            }

            _mesh.Clear();
            // SetTriangles не создаёт сабмеш сам: без явного subMeshCount индекс
            // 1 падает с "Submesh index is out of bounds".
            _mesh.subMeshCount = 2;
            _mesh.SetVertices(_vertices);
            _mesh.SetTriangles(_fillTriangles, FillSubmesh, calculateBounds: false);
            _mesh.SetTriangles(_outlineTriangles, OutlineSubmesh, calculateBounds: false);
            _mesh.bounds = BuildBounds();
            gameObject.SetActive(true);
        }

        private void BuildFill(IReadOnlyList<Vector2Int> cells, int worldHeight, float z)
        {
            _fillTriangles.Clear();
            foreach (Vector2Int cell in cells)
            {
                Vector3 center = transform.InverseTransformPoint(
                    WorldCoordinateConverter.ServerToUnityPos(cell.x, cell.y, worldHeight, z));
                int baseIndex = _vertices.Count;
                _vertices.Add(new Vector3(center.x - CellHalfSize, center.y - CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x + CellHalfSize, center.y - CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x + CellHalfSize, center.y + CellHalfSize, center.z));
                _vertices.Add(new Vector3(center.x - CellHalfSize, center.y + CellHalfSize, center.z));
                _fillTriangles.Add(baseIndex);
                _fillTriangles.Add(baseIndex + 1);
                _fillTriangles.Add(baseIndex + 2);
                _fillTriangles.Add(baseIndex);
                _fillTriangles.Add(baseIndex + 2);
                _fillTriangles.Add(baseIndex + 3);
            }
        }

        /// <summary>Рёбра границы: для каждой закрашенной клетки рисуются стороны,
        /// чей сосед не закрашен (в том числе за границей карты). Две соседние
        /// закрашенные клетки ребро между собой не рисуют — контур замкнут сам.</summary>
        private void BuildOutline(IReadOnlyList<Vector2Int> cells, int worldWidth, int worldHeight, float z)
        {
            _outlineTriangles.Clear();
            float halfWidth = PlacementHologramCatalog.OutlineWidthUnits * 0.5f;
            foreach (Vector2Int cell in cells)
            {
                Vector3 center = transform.InverseTransformPoint(
                    WorldCoordinateConverter.ServerToUnityPos(cell.x, cell.y, worldHeight, z));
                // Серверная Y растёт вниз, Unity Y — вверх: сосед по серверу
                // y+1 находится ПОД клеткой, его общая грань — на center.y - 0.5.
                if (!IsFilled(cell.x, cell.y + 1, worldWidth, worldHeight))
                {
                    AddEdgeSegment(
                        new Vector3(center.x - CellHalfSize, center.y - CellHalfSize, center.z),
                        new Vector3(center.x + CellHalfSize, center.y - CellHalfSize, center.z),
                        new Vector3(0f, -halfWidth, 0f));
                }

                if (!IsFilled(cell.x, cell.y - 1, worldWidth, worldHeight))
                {
                    AddEdgeSegment(
                        new Vector3(center.x - CellHalfSize, center.y + CellHalfSize, center.z),
                        new Vector3(center.x + CellHalfSize, center.y + CellHalfSize, center.z),
                        new Vector3(0f, halfWidth, 0f));
                }

                if (!IsFilled(cell.x - 1, cell.y, worldWidth, worldHeight))
                {
                    AddEdgeSegment(
                        new Vector3(center.x - CellHalfSize, center.y - CellHalfSize, center.z),
                        new Vector3(center.x - CellHalfSize, center.y + CellHalfSize, center.z),
                        new Vector3(-halfWidth, 0f, 0f));
                }

                if (!IsFilled(cell.x + 1, cell.y, worldWidth, worldHeight))
                {
                    AddEdgeSegment(
                        new Vector3(center.x + CellHalfSize, center.y - CellHalfSize, center.z),
                        new Vector3(center.x + CellHalfSize, center.y + CellHalfSize, center.z),
                        new Vector3(halfWidth, 0f, 0f));
                }
            }
        }

        private bool IsFilled(int x, int y, int worldWidth, int worldHeight) =>
            x >= 0 && y >= 0 && x < worldWidth && y < worldHeight &&
            _filledCells.Contains(new Vector2Int(x, y));

        /// <summary>Квадрат отрезка a→b, сдвинутого на offset по нормали.</summary>
        private void AddEdgeSegment(Vector3 a, Vector3 b, Vector3 offset)
        {
            int baseIndex = _vertices.Count;
            _vertices.Add(a - offset);
            _vertices.Add(b - offset);
            _vertices.Add(b + offset);
            _vertices.Add(a + offset);
            _outlineTriangles.Add(baseIndex);
            _outlineTriangles.Add(baseIndex + 1);
            _outlineTriangles.Add(baseIndex + 2);
            _outlineTriangles.Add(baseIndex);
            _outlineTriangles.Add(baseIndex + 2);
            _outlineTriangles.Add(baseIndex + 3);
        }

        private Bounds BuildBounds()
        {
            // Границы считаем сами: после Clear пустой bounds отсечёт меш.
            Bounds bounds = new(_vertices[0], Vector3.zero);
            for (int i = 1; i < _vertices.Count; i++)
            {
                bounds.Encapsulate(_vertices[i]);
            }

            bounds.Expand(1f);
            return bounds;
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

            if (_fillMaterial != null)
            {
                Destroy(_fillMaterial);
            }

            if (_outlineMaterial != null)
            {
                Destroy(_outlineMaterial);
            }
        }
    }
}
