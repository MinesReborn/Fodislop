#nullable enable

using System;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.ServerWindows;
public class ScrollViewerPacketBuilder : PacketUIBuilderBase<ScrollViewerPacket>
{
    // На сколько пикселей лента сдвигается за одно событие колеса.
    private const float WheelStep = 60f;

    protected override VisualElement BuildTyped(ScrollViewerPacket packet, PacketUIBuilder builder)
    {
        // Страница без прокрутки приходит с сервера другим корнем
        // (DockPanelPacket): скролл создаёт только ScrollViewerPacket —
        // клиент рендерит то, что прислано, и ничего не решает сам.
        //
        // Режим всегда VerticalAndHorizontal: Horizontal разложил бы контент в
        // строку, а внутри — обычная колонка сервера. Видимость полос — ровно
        // та, что прислал сервер.
        //
        // Лента — скроллер, у которого сервер спрятал вертикальную полосу и
        // оставил горизонтальную. Колесо мыши вращается по вертикали (delta.y),
        // а горизонтальную полосу ScrollView двигает только горизонтальный
        // сдвиг (delta.x — тачпад). Поэтому над лентой колесо листает
        // вертикальную прокрутку страницы, а сама лента стоит. Для такой ленты
        // вращение колеса двигает её горизонтальную полосу.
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
            // TrickleDown: сработать раньше собственного обработчика ScrollView — иначе лента
            // прокрутится дважды.
            scrollView.RegisterCallback<WheelEvent>(wheel =>
            {
                // Ось та же, что выбирает сам ScrollView: где больше сдвига — колеса или тачпада.
                Vector3 delta = wheel.delta;
                float turn = Mathf.Abs(delta.y) > Mathf.Abs(delta.x) ? delta.y : delta.x;
                if (Mathf.Approximately(turn, 0f))
                {
                    return;
                }

                scrollView.horizontalScroller.value += turn > 0 ? WheelStep : -WheelStep;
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
