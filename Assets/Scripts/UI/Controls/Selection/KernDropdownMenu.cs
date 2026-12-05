#nullable enable

using UnityEngine.UIElements;

using Kern.UI.Screens;

namespace Kern.UI.Controls;

// Раскрытое меню DropdownField (GenericDropdownMenu) движок крепит к корню панели,
// а не к полю, которое его открыло, — вне окна и его скина. Поэтому чинится на
// корне, одно на все списки игры: окна сервера, настройки, ворота.
//
// Список меню прокручивается только вниз. Движок создаёт его ScrollView в
// режиме VerticalAndHorizontal, и снизу списка появляется горизонтальная
// полоса: видимость полос ScrollView пишет инлайном, из USS её не убрать.
public static class KernDropdownMenu
{
    private const string TrackedClass = "kern-dropdown-menu";

    public static void Attach(VisualElement visualTree) =>
        visualTree.RegisterCallback<AttachToPanelEvent>(HandleAttachToPanel);

    public static void Detach(VisualElement visualTree) =>
        visualTree.UnregisterCallback<AttachToPanelEvent>(HandleAttachToPanel);

    private static void HandleAttachToPanel(AttachToPanelEvent evt)
    {
        if (evt.target is VisualElement target)
        {
            Apply(target);
        }
    }

    // Цель события — контейнер меню или любой его потомок: поднимаемся до контейнера.
    internal static bool Apply(VisualElement target)
    {
        VisualElement? menu = null;
        for (VisualElement? node = target; node != null; node = node.parent)
        {
            if (node.ClassListContains(GenericDropdownMenu.ussClassName))
            {
                menu = node;
                break;
            }
        }

        if (menu == null || menu.ClassListContains(TrackedClass))
        {
            return false;
        }

        menu.AddToClassList(TrackedClass);
        ScrollView? list = menu.Q<ScrollView>();
        if (list != null)
        {
            list.mode = ScrollViewMode.Vertical;
        }

        // Корневой пересмотр KernVector подхватывает меню лишь к следующему тику
        // (полсекунды): галочка текущей строки появилась бы с запозданием.
        KernVector.Attach(menu);
        return true;
    }
}
