#nullable enable

using System;
using Kern.Core.Interfaces;
using Kern.UI.Screens;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components;
using UnityEngine;
using UnityEngine.UIElements;

using Kern.AssetPipeline.Loading;

namespace Kern.UI.ServerWindows;
public class PacketUIBuilder
{
    private readonly IAssetLoader _assetLoader;
    private readonly IAsyncOperationSupervisor _operations;
    private readonly IWebAssetLoader _webAssetLoader;
    private readonly PacketUIBuilderFactory _builderFactory = new();

    public PacketUIBuilder(
        IAssetLoader assetLoader,
        IAsyncOperationSupervisor operations,
        IWebAssetLoader webAssetLoader)
    {
        _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _webAssetLoader = webAssetLoader ?? throw new ArgumentNullException(nameof(webAssetLoader));
    }

    internal IAssetLoader AssetLoader => _assetLoader;
    internal IAsyncOperationSupervisor Operations => _operations;
    internal IWebAssetLoader WebAssetLoader => _webAssetLoader;

    public VisualElement Build(IGUIComponentPacket packet)
    {
        PacketUIBuilderBase? builder = _builderFactory.CreateBuilder(packet);
        if (builder == null)
        {
            string message = $"[PacketUI] Unsupported GUI component: {packet.GetType().FullName} " +
                $"(code {packet.PacketCode}).";
            Debug.LogError(message);
            throw new NotSupportedException(message);
        }

        VisualElement element = builder.Build(packet, this);
        StyleApplicator.ApplyStyles(element, packet);
        ApplyCanvasGeometry(element, packet);
        element.userData = packet;

        // Форма кнопки (AttachedPropertyKeys.ButtonShape = "notched"): класс
        // задаёт только силуэт со срезом правого верхнего угла. Заливка и
        // рамка приходят из Style пакета: их цвет уходит в перекрытие
        // KernVector (--shape-color мимо USS), потому что плоский
        // background-color срез не показывает.
        if (string.Equals(
                AttachedProperties.Find(packet, AttachedPropertyKeys.ButtonShape),
                ButtonShapeValues.Notched,
                StringComparison.Ordinal))
        {
            element.AddToClassList("packet-window-button--notched");
            if (packet.Style is { } style)
            {
                // Плоский фон из Style рисуется поверх формы и закрывает срез:
                // цвет уходит в KernVector, инлайновый фон сбрасывается до USS
                // (класс держит прозрачный фон, срез показывает то, что под кнопкой).
                KernVector.SetShapeFill(element,
                    new Color32(style.Background.R, style.Background.G, style.Background.B, style.Background.A));
                element.style.backgroundColor = StyleKeyword.Undefined;
            }
        }

        return element;
    }

    public void AddChildren(VisualElement parent, IContainerComponentPacket packet)
    {
        foreach (IGUIComponentPacket childPacket in packet.Children)
        {
            parent.Add(Build(childPacket));
        }
    }

    private static void ApplyCanvasGeometry(VisualElement element, IGUIComponentPacket packet)
    {
        if (packet.AttachedProperties == null || packet.AttachedProperties.Length == 0)
        {
            return;
        }

        IStyle style = element.style;
        bool absolute = false;

        if (TryGeometryValue(packet, AttachedPropertyKeys.CanvasX, out float left))
        {
            style.left = left;
            absolute = true;
        }

        if (TryGeometryValue(packet, AttachedPropertyKeys.CanvasY, out float top))
        {
            style.top = top;
            absolute = true;
        }

        if (TryGeometryValue(packet, AttachedPropertyKeys.CanvasWidth, out float width))
        {
            if (width <= 0f)
            {
                throw new InvalidOperationException($"{AttachedPropertyKeys.CanvasWidth} must be positive.");
            }

            style.width = width;
            absolute = true;
        }

        if (TryGeometryValue(packet, AttachedPropertyKeys.CanvasHeight, out float height))
        {
            if (height <= 0f)
            {
                throw new InvalidOperationException($"{AttachedPropertyKeys.CanvasHeight} must be positive.");
            }

            style.height = height;
            absolute = true;
        }

        // Размер без позиции: работает в любом контейнере, абсолютным элемент
        // не делает — в отличие от Canvas.*, у которого ширина/высота неотделимы
        // от позиционирования.
        if (TryGeometryValue(packet, AttachedPropertyKeys.ElementWidth, out float elementWidth))
        {
            if (elementWidth <= 0f)
            {
                throw new InvalidOperationException($"{AttachedPropertyKeys.ElementWidth} must be positive.");
            }

            style.width = elementWidth;
        }

        if (TryGeometryValue(packet, AttachedPropertyKeys.ElementHeight, out float elementHeight))
        {
            if (elementHeight <= 0f)
            {
                throw new InvalidOperationException($"{AttachedPropertyKeys.ElementHeight} must be positive.");
            }

            style.height = elementHeight;
        }

        if (absolute)
        {
            element.AddToClassList("abs");
        }
    }

    private static bool TryGeometryValue(IGUIComponentPacket packet, string key, out float value)
    {
        if (!AttachedProperties.Has(packet, key))
        {
            value = 0f;
            return false;
        }

        if (!AttachedProperties.TryGetFloat(packet, key, out value) ||
            float.IsNaN(value) || float.IsInfinity(value))
        {
            string raw = AttachedProperties.Find(packet, key) ?? string.Empty;
            throw new InvalidOperationException(
                $"Invalid {key}='{raw}' on {packet.GetType().Name}.");
        }

        return true;
    }
}
