#nullable enable

using System;
using Kern.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Map;

internal sealed class MapTextureController
{
    private int _lastPanelWidth = -1;
    private int _lastPanelHeight = -1;

    public int TexWidth { get; private set; }

    public int TexHeight { get; private set; }

    public RenderTexture? MapTexture { get; private set; }

    public bool CheckPanelResize(VisualElement? mapViewport)
    {
        if (mapViewport == null)
        {
            return false;
        }

        Rect panelRect = mapViewport.worldBound;
        int curW = panelRect.width > 0f ? Mathf.RoundToInt(panelRect.width) : 0;
        int curH = panelRect.height > 0f ? Mathf.RoundToInt(panelRect.height) : 0;
        return curW > 0 && curH > 0 && (curW != _lastPanelWidth || curH != _lastPanelHeight);
    }

    public void InitTexture(VisualElement mapViewport, Image? mapImage)
    {
        Rect panelRect = mapViewport.worldBound;

        MapViewportBounds.CalculateTextureDimensions(
            panelRect.width,
            panelRect.height,
            out int texW,
            out int texH);

        TexWidth = texW;
        TexHeight = texH;

        _lastPanelWidth = panelRect.width > 0f ? Mathf.RoundToInt(panelRect.width) : 0;
        _lastPanelHeight = panelRect.height > 0f ? Mathf.RoundToInt(panelRect.height) : 0;

        DestroyTexture();

        // Палитра пишется compute-шейдером уже в linear; ReadWrite.Default
        // в Linear-проекте дал бы RT sRGB-флаг — decode при выборке темнил
        // бы карту, и по-разному на Metal и D3D11.
        MapTexture = new RenderTexture(TexWidth, TexHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            name = "WorldMapRenderTexture",
            enableRandomWrite = true,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        MapTexture.Create();

        if (mapImage != null)
        {
            mapImage.image = MapTexture;
        }
    }

    public void DestroyTexture()
    {
        if (MapTexture != null)
        {
            if (MapTexture.IsCreated())
            {
                MapTexture.Release();
            }

            UnityEngine.Object.Destroy(MapTexture);
            MapTexture = null;
        }
    }
}
