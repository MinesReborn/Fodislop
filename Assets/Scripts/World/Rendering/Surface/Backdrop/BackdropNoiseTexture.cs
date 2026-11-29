#nullable enable

using System;
using UnityEngine;

namespace Kern.World;

/// <summary>
/// Periodic value noise for the backdrop shaders: four independent channels that tile
/// seamlessly, so any octave of them repeats without a seam.
/// </summary>
internal static class BackdropNoiseTexture
{
    public const int Size = 512;
    private const int LatticeCells = 64;

    public static Texture2D Create()
    {
        const int Channels = 4;
        var lattice = new float[Channels, LatticeCells * LatticeCells];
        for (int channel = 0; channel < Channels; channel++)
        {
            for (int cell = 0; cell < LatticeCells * LatticeCells; cell++)
            {
                lattice[channel, cell] = BackdropContent.Hash01(
                    cell % LatticeCells,
                    cell / LatticeCells,
                    17 + channel * 31,
                    0);
            }
        }

        var pixels = new Color32[Size * Size];
        Span<byte> channels = stackalloc byte[Channels];
        for (int y = 0; y < Size; y++)
        {
            float gridY = (y + 0.5f) / Size * LatticeCells;
            int row = (int)gridY;
            float blendY = Smooth(gridY - row);
            int nextRow = (row + 1) % LatticeCells;
            for (int x = 0; x < Size; x++)
            {
                float gridX = (x + 0.5f) / Size * LatticeCells;
                int column = (int)gridX;
                float blendX = Smooth(gridX - column);
                int nextColumn = (column + 1) % LatticeCells;
                for (int channel = 0; channel < Channels; channel++)
                {
                    float near = lattice[channel, row * LatticeCells + column] * (1f - blendX)
                        + lattice[channel, row * LatticeCells + nextColumn] * blendX;
                    float far = lattice[channel, nextRow * LatticeCells + column] * (1f - blendX)
                        + lattice[channel, nextRow * LatticeCells + nextColumn] * blendX;
                    channels[channel] = (byte)Mathf.RoundToInt((near * (1f - blendY) + far * blendY) * 255f);
                }

                pixels[y * Size + x] = new Color32(channels[0], channels[1], channels[2], channels[3]);
            }
        }

        var texture = new Texture2D(
            Size,
            Size,
            TextureFormat.RGBA32,
            mipChain: true,
            linear: true)
        {
            name = "SurfaceBackdrop Noise",
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 0,
        };
        texture.SetPixels32(pixels);
        // Mipmaps keep detail from aliasing where the blocks recede into the distance.
        texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return texture;
    }

    private static float Smooth(float fraction)
    {
        fraction = Mathf.Clamp01(fraction);
        return fraction * fraction * (3f - 2f * fraction);
    }
}
