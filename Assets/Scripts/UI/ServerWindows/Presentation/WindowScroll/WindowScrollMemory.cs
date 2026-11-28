#nullable enable

using System;
using System.Collections.Generic;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.ServerWindows;

/// <summary>
/// Прокрутка скроллеров одного рендера окна. Сервер перерисовывает окно на
/// каждое действие парой CloseWindow + OpenWindow, и новый рендер начинался
/// с начала: лента скинов после «Надеть» отматывалась к первой карточке.
/// Память снимает положения скроллеров закрываемого окна и возвращает их
/// рендеру, который его сменяет. Скроллер узнаётся по имени пакета, если
/// сервер его назвал, иначе по порядку в окне; ось переносится, только пока
/// полоса прокрутки этой оси открыта в обоих рендерах.
/// </summary>
internal sealed class WindowScrollMemory
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    private WindowScrollMemory(string family)
    {
        Family = family;
    }

    private string Family { get; }

    private readonly record struct Entry(Vector2 Offset, bool ScrollsHorizontally, bool ScrollsVertically);

    public static WindowScrollMemory Capture(string tag, VisualElement frame)
    {
        var memory = new WindowScrollMemory(FamilyOf(tag));
        List<(ScrollView ScrollView, ScrollViewerPacket Packet)> scrollViewers = CollectScrollViewers(frame);
        for (int index = 0; index < scrollViewers.Count; index++)
        {
            (_, ScrollViewerPacket packet) = scrollViewers[index];
            memory._entries[Key(packet.Name, index)] = new Entry(
                scrollViewers[index].ScrollView.scrollOffset,
                packet.HorizontalScrollBar != ScrollbarVisibility.Hidden,
                packet.VerticalScrollBar != ScrollbarVisibility.Hidden);
        }

        return memory;
    }

    /// <summary>
    /// Вернуть прокрутку окну, которое сменяет снятое: отрисовке того же
    /// окна. Иному окну ничего не достаётся — оно начинается с начала.
    /// </summary>
    public void Restore(string tag, VisualElement frame)
    {
        if (Family.Length == 0 || Family != FamilyOf(tag))
        {
            return;
        }

        List<(ScrollView ScrollView, ScrollViewerPacket Packet)> scrollViewers = CollectScrollViewers(frame);
        for (int index = 0; index < scrollViewers.Count; index++)
        {
            (ScrollView scrollView, ScrollViewerPacket packet) = scrollViewers[index];
            if (!_entries.TryGetValue(Key(packet.Name, index), out Entry entry))
            {
                continue;
            }

            var offset = new Vector2(
                entry.ScrollsHorizontally && packet.HorizontalScrollBar != ScrollbarVisibility.Hidden
                    ? entry.Offset.x
                    : 0f,
                entry.ScrollsVertically && packet.VerticalScrollBar != ScrollbarVisibility.Hidden
                    ? entry.Offset.y
                    : 0f);
            if (offset != Vector2.zero)
            {
                scrollView.scrollOffset = offset;
            }
        }
    }

    // Только скроллеры пакета: элемент строится из пакета и несёт его в userData.
    private static List<(ScrollView ScrollView, ScrollViewerPacket Packet)> CollectScrollViewers(VisualElement frame)
    {
        List<(ScrollView ScrollView, ScrollViewerPacket Packet)> scrollViewers = [];
        foreach (ScrollView scrollView in frame.Query<ScrollView>().ToList())
        {
            if (scrollView.userData is ScrollViewerPacket packet)
            {
                scrollViewers.Add((scrollView, packet));
            }
        }

        return scrollViewers;
    }

    // Сервер называет скроллер, когда тот живёт в окне не один (тела вкладок,
    // ленты): соседней вкладке или подвиду с другим именем прокрутка не
    // достаётся. Без имени скроллер узнаётся по порядку в окне.
    private static string Key(string name, int index) =>
        name.Length > 0 ? name : FormattableString.Invariant($"#{index}");

    // Тег выдаёт сервер: «w» + счётчик отрисовок + хинт окна («w12resp» →
    // «w13resp», ProtocolWindow.MakeTag). Отрисовки одного окна отличаются
    // только счётчиком, поэтому семейство — хвост тега после него.
    private static string FamilyOf(string tag)
    {
        int index = tag.Length > 0 && tag[0] == 'w' ? 1 : 0;
        while (index < tag.Length && char.IsDigit(tag[index]))
        {
            index++;
        }

        return tag[index..];
    }
}
