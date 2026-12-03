#nullable enable

using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace Kern.Core.Interfaces;
public interface IRuntimeAssetPaths
{
    UniTask EnsureReadyAsync();

    /// <summary>Textures shipped as client-owned content, such as UI, item icons and the surface scene.</summary>
    IReadOnlyList<string> GetEmbeddedTextureFilenames();

    /// <summary>Looks up bytes in the local embedded package.</summary>
    byte[]? GetTextureBytes(string relativePath);
}
