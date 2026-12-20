#nullable enable

using System;
using System.Collections.Generic;
using Kern.World;
using Kern.Core.Interfaces;
using UnityEngine;

using Kern.AssetPipeline.Loading;
using Kern.UI.Screens;

namespace Kern.UI.Map;

internal sealed class MinimapTextureRenderer : IDisposable
{
    private static readonly Color32 s_pathColor = new(255, 214, 0, 255);
    private static readonly Color32 s_pathTargetColor = new(255, 255, 255, 255);

    // Знак места в клетках: своя метка — 3×3 (макет world.js drawMinimap: 6×6 px при клетке 2 px),
    // известное здание — 2×2, меньше метки.
    private const int MarkDotSize = 3;
    private const int BuildingDotSize = 2;

    private readonly MapViewportRenderer _viewportRenderer = new();
    private readonly int _uiSize;
    private readonly Color32[] _overlayPixels;
    private int _drawnOverlayPixels;

    public MinimapTextureRenderer(int uiSize)
    {
        _uiSize = uiSize;
        _overlayPixels = new Color32[uiSize * uiSize];
        PathOverlay = RuntimeTextureFactory.CreateRGBA32NoMip(
            uiSize,
            uiSize,
            "MinimapPathOverlay",
            RuntimeTextureColorSpace.Srgb,
            FilterMode.Point,
            TextureWrapMode.Clamp);
        PathOverlay.SetPixelData(_overlayPixels, 0);
        PathOverlay.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        DynamicAtlasConfigurator.RegisterRuntimeRedrawn(PathOverlay);
    }

    // Transparent texture over the minimap: the remaining click route and the places.
    public Texture2D PathOverlay { get; }

    public void CacheCellColors(MapManager mapManager) =>
        _viewportRenderer.InitColorTable(mapManager);

    public Vector2Int PixelToServerCell(int pixelX, int pixelY, int playerX, int playerY) =>
        MapProjection.MinimapPixelToServerCell(pixelX, pixelY, playerX, playerY, _uiSize);

    public Vector2Int ServerCellToPixel(int serverX, int serverY, int playerX, int playerY) =>
        MapProjection.ServerCellToMinimapPixel(serverX, serverY, playerX, playerY, _uiSize);

    /// <param name="marks">Метки игрока; null — слой меток выключен.</param>
    /// <param name="buildings">Известные здания; null — слой зданий выключен.</param>
    public bool TryRender(
        RenderTexture? texture,
        bool isPresentationStable,
        int playerX,
        int playerY,
        int worldWidth,
        int worldHeight,
        MapCellSampler cellSampler,
        IClickPathWalker? pathWalker,
        IReadOnlyList<Vector2Int>? fallbackPath,
        IReadOnlyList<MapMark>? marks,
        IReadOnlyCollection<KnownBuilding>? buildings,
        Action? markDirty,
        bool drawPlayerMarker = true)
    {
        if (!isPresentationStable)
        {
            return false;
        }

        IReadOnlyList<Vector2Int>? path = pathWalker?.Path ?? fallbackPath;
        int pathStartIndex = pathWalker?.PathIndex ?? 0;
        bool hasLoadedCells = Render(
            texture,
            playerX,
            playerY,
            worldWidth,
            worldHeight,
            cellSampler,
            drawPlayerMarker ? path : null,
            pathStartIndex,
            marks,
            buildings);
        markDirty?.Invoke();
        return hasLoadedCells;
    }

    public bool Render(
        RenderTexture? texture,
        int playerX,
        int playerY,
        int worldWidth,
        int worldHeight,
        MapCellSampler cellSampler,
        IReadOnlyList<Vector2Int>? clickPath,
        int pathStartIndex,
        IReadOnlyList<MapMark>? marks = null,
        IReadOnlyCollection<KnownBuilding>? buildings = null)
    {
        bool loaded = _viewportRenderer.Render(
            texture,
            worldWidth,
            worldHeight,
            cellSampler,
            null,
            _uiSize,
            _uiSize,
            1f,
            playerX,
            playerY);
        DrawOverlay(clickPath, pathStartIndex, marks, buildings, playerX, playerY);
        return loaded;
    }

    // Верхний слой миникарты: остаток клик-маршрута — жёлтые клетки, цель белая; поверх — известные
    // здания и свои метки (макет world.js drawMinimap: метка дальше видимого стоит в краю).
    // Загрузка текстуры пропускается, пока рисовать нечего.
    private void DrawOverlay(
        IReadOnlyList<Vector2Int>? clickPath,
        int pathStartIndex,
        IReadOnlyList<MapMark>? marks,
        IReadOnlyCollection<KnownBuilding>? buildings,
        int playerX,
        int playerY)
    {
        int count = clickPath?.Count ?? 0;
        if (count == 0 && (buildings?.Count ?? 0) == 0 && (marks?.Count ?? 0) == 0 && _drawnOverlayPixels == 0)
        {
            return;
        }

        Array.Clear(_overlayPixels, 0, _overlayPixels.Length);
        _drawnOverlayPixels = 0;
        for (int i = Math.Max(0, pathStartIndex); i < count; i++)
        {
            Vector2Int cell = clickPath![i];
            Vector2Int pixel = ServerCellToPixel(cell.x, cell.y, playerX, playerY);
            if (pixel.x < 0 || pixel.y < 0 || pixel.x >= _uiSize || pixel.y >= _uiSize)
            {
                continue;
            }

            _overlayPixels[(pixel.y * _uiSize) + pixel.x] = i == count - 1 ? s_pathTargetColor : s_pathColor;
            _drawnOverlayPixels++;
        }

        if (buildings != null)
        {
            foreach (KnownBuilding building in buildings)
            {
                BuildingMarkKind kind = MapBuildingGeometry.KindOf(building.Type);
                if (kind == BuildingMarkKind.None)
                {
                    continue;
                }

                Vector2Int pixel = ServerCellToPixel(building.Cell.x, building.Cell.y, playerX, playerY);
                if (pixel.x < 0 || pixel.y < 0 || pixel.x >= _uiSize || pixel.y >= _uiSize)
                {
                    continue;
                }

                Stamp(pixel.x, pixel.y, BuildingDotSize, MapPlaceColors.ForBuilding(kind));
            }
        }

        if (marks != null)
        {
            foreach (MapMark mark in marks)
            {
                Vector2Int pixel = ServerCellToPixel(mark.X, mark.Y, playerX, playerY);
                MinimapCellProjection.ClampToEdge(ref pixel, _uiSize);
                int half = MarkDotSize / 2;
                Stamp(pixel.x - half, pixel.y - half, MarkDotSize, MapPlaceColors.Marks[mark.ColorIndex]);
            }
        }

        PathOverlay.SetPixelData(_overlayPixels, 0);
        PathOverlay.Apply(updateMipmaps: false, makeNoLongerReadable: false);
    }

    // Квадрат size×size с углом в пикселе (left, top); за краем поля лишние пиксели срезаются.
    private void Stamp(int left, int top, int size, Color32 color)
    {
        for (int y = top; y < top + size; y++)
        {
            if (y < 0 || y >= _uiSize)
            {
                continue;
            }

            for (int x = left; x < left + size; x++)
            {
                if (x < 0 || x >= _uiSize)
                {
                    continue;
                }

                _overlayPixels[(y * _uiSize) + x] = color;
                _drawnOverlayPixels++;
            }
        }
    }

    public void Dispose()
    {
        _viewportRenderer.Dispose();
        UnityEngine.Object.Destroy(PathOverlay);
    }
}
