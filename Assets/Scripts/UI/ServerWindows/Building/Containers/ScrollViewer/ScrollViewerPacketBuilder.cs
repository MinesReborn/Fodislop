#nullable enable

using System;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using UnityEngine.UIElements;

namespace Kern.UI.ServerWindows;
public class ScrollViewerPacketBuilder : PacketUIBuilderBase<ScrollViewerPacket>
{
    // Шаг колеса мыши вбок (px) для sideways-only скроллеров.
    private const float WheelStep = 60f;

    protected override VisualElement BuildTyped(ScrollViewerPacket packet, PacketUIBuilder builder)
    {
        // Страница без прокрутки приходит с сервера другим корнем
        // (DockPanelPacket): скролл создаёт только ScrollViewerPacket —
        // клиент рендерит то, что прислано, и ничего не решает сам.
        // Режим остаётся VerticalAndHorizontal (Horizontal развернул бы
        // контент в строку), но когда вертикаль погашена сервером
        // (Hidden), а горизонтальная жива, колесо мыши подводим к
        // горизонтальной полосе: иначе оно тянется к вертикальному
        // скроллеру и лента стоит на месте.
        var sidewaysOnly = packet.VerticalScrollBar == ScrollbarVisibility.Hidden
            && packet.HorizontalScrollBar != ScrollbarVisibility.Hidden;
        var scrollView = new ScrollView(ScrollViewMode.VerticalAndHorizontal)
        {
            name = packet.Name,
            horizontalScrollerVisibility = MapScrollVisibility(packet.HorizontalScrollBar),
            verticalScrollerVisibility = MapScrollVisibility(packet.VerticalScrollBar),
        };
        if (sidewaysOnly)
        {
            // TrickleDown — чтобы сработать раньше внутреннего обработчика
            // ScrollView: он крутит вертикальную полосу и глотает событие.
            scrollView.RegisterCallback<WheelEvent>(wheel =>
            {
                scrollView.horizontalScroller.value += wheel.delta.y > 0 ? WheelStep : -WheelStep;
                wheel.StopPropagation();
            }, TrickleDown.TrickleDown);
        }
        scrollView.verticalScroller.AddToClassList("packet-scrollbar");
        scrollView.verticalScroller.AddToClassList("packet-scrollbar--vertical");
        scrollView.horizontalScroller.AddToClassList("packet-scrollbar");
        scrollView.horizontalScroller.AddToClassList("packet-scrollbar--horizontal");

        builder.AddChildren(scrollView.contentContainer, packet);
        return scrollView;
    }

    private static ScrollerVisibility MapScrollVisibility(ScrollbarVisibility visibility)
    {
        return visibility switch
        {
            ScrollbarVisibility.Hidden => ScrollerVisibility.Hidden,
            ScrollbarVisibility.Auto => ScrollerVisibility.Auto,
            ScrollbarVisibility.Visible => ScrollerVisibility.AlwaysVisible,
            _ => throw new InvalidOperationException(
                $"Invalid ScrollbarVisibility value {(int)visibility}."),
        };
    }
}
