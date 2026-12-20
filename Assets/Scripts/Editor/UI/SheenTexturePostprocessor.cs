#nullable enable

using UnityEditor;
using UnityEngine;

namespace Kern.Editor;

/// <summary>
/// Импорт текстур-подводок (Assets/.../Settings/Window/Textures): без сжатия —
/// блочное сжатие на дизеринговом градиенте возвращает бэндинг, ради которого
/// текстура и генерируется; sRGB, clamp, без мипмапов (растягивается на всю
/// вкладку, дальние уровни не нужны).
/// </summary>
public sealed class SheenTexturePostprocessor : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.Contains("Settings/Window/Textures/"))
        {
            return;
        }

        if (assetImporter is TextureImporter importer)
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.sRGBTexture = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
        }
    }
}
