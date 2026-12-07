#nullable enable

using Kern.World;
using MinesServer.Data;
using UnityEngine;

namespace Kern.UI.Map;

/// <summary>Shared server-cell projection and unknown-cell appearance for all map surfaces.</summary>
internal static class MapProjection
{
    public static readonly Color32 UnknownCellSolidColor = new(54, 50, 76, 255);

    public static Color32[] BuildCellColorTable(MapManager manager)
    {
        var colors = new Color32[256];
        for (int i = 0; i < colors.Length; i++)
        {
            CellType type = (CellType)i;
            Color32 color = manager.GetCellMinimapColor32(type);
            color.a = 255;
            colors[i] = color;
        }

        return colors;
    }

    public static Vector2 ServerCellToTexturePixel(
        float serverX,
        float serverY,
        float centerX,
        float centerY,
        float cellsPerPixel,
        int width,
        int height)
    {
        return new Vector2(
            (serverX - centerX) / cellsPerPixel + width * 0.5f,
            height * 0.5f - 1f - (serverY - centerY) / cellsPerPixel);
    }

    public static Vector2 MapPixelToServer(
        float pixelX,
        float pixelY,
        float centerX,
        float centerY,
        float cellsPerPixel,
        int width,
        int height)
    {
        return new Vector2(
            MapPixelXToServer(pixelX, centerX, cellsPerPixel, width),
            MapPixelYToServer(pixelY, centerY, cellsPerPixel, height));
    }

    public static float MapPixelXToServer(float pixelX, float centerX, float cellsPerPixel, int width) =>
        centerX + (pixelX - width * 0.5f) * cellsPerPixel;

    public static float MapPixelYToServer(float pixelY, float centerY, float cellsPerPixel, int height) =>
        centerY + (pixelY - height * 0.5f) * cellsPerPixel;

    public static Vector2 MapPixelDeltaToServer(float pixelDeltaX, float pixelDeltaY, float cellsPerPixel)
    {
        return new Vector2(pixelDeltaX * cellsPerPixel, pixelDeltaY * cellsPerPixel);
    }

    public static Vector2Int MinimapPixelToServerCell(
        int pixelX,
        int pixelY,
        int centerX,
        int centerY,
        int size) => MinimapCellProjection.PixelToServerCell(pixelX, pixelY, centerX, centerY, size);

    public static Vector2Int ServerCellToMinimapPixel(
        int serverX,
        int serverY,
        int centerX,
        int centerY,
        int size) => MinimapCellProjection.ServerCellToPixel(serverX, serverY, centerX, centerY, size);

    /// <summary>Вид карты мира: центр в клетках сервера, клеток на пиксель текстуры и размер текстуры.
    /// Все слои карты (сетка, метки, здания, линии, радиусы) получают его одним значением.</summary>
    public readonly struct MapView
    {
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float CellsPerPixel;
        public readonly int TexWidth;
        public readonly int TexHeight;

        public MapView(float centerX, float centerY, float cellsPerPixel, int texWidth, int texHeight)
        {
            CenterX = centerX;
            CenterY = centerY;
            CellsPerPixel = cellsPerPixel;
            TexWidth = texWidth;
            TexHeight = texHeight;
        }

        public bool IsValid => CellsPerPixel > 0f && TexWidth > 0 && TexHeight > 0;

        /// <summary>Клетка по левому краю видимой области.</summary>
        public float LeftCell => CenterX - TexWidth * 0.5f * CellsPerPixel;

        public float TopCell => CenterY - TexHeight * 0.5f * CellsPerPixel;
    }

    /// <summary>
    /// Центр клетки сервера в пикселях текстуры карты. Обратно к <see cref="MapPixelToServer"/>:
    /// пиксель карты растёт вниз вместе с клеткой Y сервера (ось Y вниз на обеих сторонах).
    /// </summary>
    public static Vector2 ServerCellCenterToMapPixel(float cellX, float cellY, in MapView view) =>
        new Vector2(cellX + 0.5f - view.LeftCell, cellY + 0.5f - view.TopCell) / view.CellsPerPixel;

    /// <summary>
    /// Пиксель текстуры карты → пиксель панели: текстура растягивается на элемент (её размер
    /// ограничен MapViewportBounds), слой должен повторять это растяжение.
    /// </summary>
    public static Vector2 MapPixelToPanel(Vector2 mapPixel, in MapView view, float panelWidth, float panelHeight) => new(
        mapPixel.x * panelWidth / view.TexWidth,
        mapPixel.y * panelHeight / view.TexHeight);

    /// <summary>Центр клетки сервера в пикселях панели (от верхнего левого угла поля карты).</summary>
    public static Vector2 ServerCellCenterToPanel(float cellX, float cellY, in MapView view, float panelWidth, float panelHeight) =>
        MapPixelToPanel(ServerCellCenterToMapPixel(cellX, cellY, view), view, panelWidth, panelHeight);

    /// <summary>Экранных пикселей панели приходится на одну клетку.</summary>
    public static float PanelPixelsPerCell(in MapView view, float panelWidth) =>
        panelWidth / view.TexWidth / view.CellsPerPixel;

    /// <summary>Клетка под курсором: пиксель панели → клетка сервера. Вне поля — null.</summary>
    public static Vector2Int? PanelPointToCell(Vector2 panelPoint, in MapView view, float panelWidth, float panelHeight)
    {
        if (!view.IsValid || panelWidth <= 0f || panelHeight <= 0f)
        {
            return null;
        }

        if (panelPoint.x < 0f || panelPoint.y < 0f || panelPoint.x >= panelWidth || panelPoint.y >= panelHeight)
        {
            return null;
        }

        Vector2 server = MapPixelToServer(
            panelPoint.x * view.TexWidth / panelWidth,
            panelPoint.y * view.TexHeight / panelHeight,
            view.CenterX,
            view.CenterY,
            view.CellsPerPixel,
            view.TexWidth,
            view.TexHeight);
        return new Vector2Int(Mathf.FloorToInt(server.x), Mathf.FloorToInt(server.y));
    }

    /// <summary>Точка попадает в поле с запасом margin пикселей панели за каждым краем (пин с подписью не срезается раньше времени).</summary>
    public static bool IsVisibleOnPanel(Vector2 panelPoint, float panelWidth, float panelHeight, float margin) =>
        panelPoint.x >= -margin && panelPoint.x <= panelWidth + margin &&
        panelPoint.y >= -margin && panelPoint.y <= panelHeight + margin;

    /// <summary>Виден ли на панели круг в клетках (центр — клетка): центр в поле с запасом радиуса.</summary>
    public static bool IsCircleVisibleOnPanel(
        Vector2Int cell,
        float radiusCells,
        in MapView view,
        float panelWidth,
        float panelHeight)
    {
        float radiusPixels = radiusCells / view.CellsPerPixel * panelWidth / view.TexWidth;
        Vector2 center = ServerCellCenterToPanel(cell.x, cell.y, view, panelWidth, panelHeight);
        return center.x >= -radiusPixels && center.x <= panelWidth + radiusPixels &&
               center.y >= -radiusPixels && center.y <= panelHeight + radiusPixels;
    }

    public static Color32 UnknownCellColor(int serverX, int serverY, float cellsPerPixel = 1f)
    {
        bool stripe = ((serverX + serverY) & 3) < 2;
        Color32 stripeColor = stripe ? new Color32(66, 60, 92, 255) : new Color32(40, 38, 58, 255);
        if (cellsPerPixel <= 1f)
        {
            return stripeColor;
        }

        if (cellsPerPixel >= 2f)
        {
            return UnknownCellSolidColor;
        }

        return Color32.Lerp(stripeColor, UnknownCellSolidColor, cellsPerPixel - 1f);
    }

    public static Color32 SampleCellColor(
        MapCellSampler sampler,
        Color32[] cellColors,
        int serverX,
        int serverY,
        int worldWidth,
        int worldHeight,
        Color32 outOfBoundsColor,
        out bool hasLoadedCell,
        float cellsPerPixel = 1f)
    {
        hasLoadedCell = false;
        if (serverX < 0 || serverX >= worldWidth || serverY < 0 || serverY >= worldHeight)
        {
            return outOfBoundsColor;
        }

        if (!sampler.TryGetCell(serverX, serverY, out CellType type) || type == CellType.Unloaded)
        {
            return UnknownCellColor(serverX, serverY, cellsPerPixel);
        }

        hasLoadedCell = true;
        return cellColors[(byte)type];
    }
}
