#nullable enable

using UnityEngine;

namespace Kern.UI.Map;

internal static class MinimapCellProjection
{
    public static Vector2Int PixelToServerCell(
        int pixelX,
        int pixelY,
        int centerX,
        int centerY,
        int size)
    {
        int upperHalfSize = size / 2;
        int lowerHalfSize = (size - 1) / 2;
        return new Vector2Int(
            centerX - upperHalfSize + pixelX,
            centerY + lowerHalfSize - pixelY);
    }

    public static Vector2Int ServerCellToPixel(
        int serverX,
        int serverY,
        int centerX,
        int centerY,
        int size)
    {
        int upperHalfSize = size / 2;
        int lowerHalfSize = (size - 1) / 2;
        return new Vector2Int(
            serverX - centerX + upperHalfSize,
            centerY + lowerHalfSize - serverY);
    }

    /// <summary>
    /// Знак клетки за краем поля прижимается к краю: метка дальше видимого всё равно
    /// показывает направление (макет world.js drawMinimap). Отступ в один пиксель держит
    /// знак 3×3 целиком. True — клетка была за краем поля.
    /// </summary>
    public static bool ClampToEdge(ref Vector2Int pixel, int size)
    {
        int min = 1;
        int max = size - 2;
        bool outside = pixel.x < min || pixel.x > max || pixel.y < min || pixel.y > max;
        pixel = new Vector2Int(
            Mathf.Clamp(pixel.x, min, max),
            Mathf.Clamp(pixel.y, min, max));
        return outside;
    }
}
