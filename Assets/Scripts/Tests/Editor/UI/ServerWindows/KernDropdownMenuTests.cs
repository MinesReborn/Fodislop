#nullable enable

using Kern.UI.Controls;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Kern.Tests.UI;

/// <summary>
/// Раскрытое меню DropdownField живёт в корне панели и прокручивается только
/// вниз: движок создаёт его список в режиме VerticalAndHorizontal, и снизу
/// списка появляется горизонтальная полоса (репорт: в меню выбора умения
/// снизу белая полоса прокрутки).
/// </summary>
[TestFixture]
public class KernDropdownMenuTests
{
    // Дерево GenericDropdownMenu: контейнер → рамка → список → строки.
    private static VisualElement Menu()
    {
        var menu = new VisualElement();
        menu.AddToClassList(GenericDropdownMenu.ussClassName);
        var frame = new VisualElement();
        var list = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
        list.Add(new VisualElement());
        frame.Add(list);
        menu.Add(frame);
        return menu;
    }

    [Test]
    public void MenuContainerAttached_ListBecomesVerticalOnly()
    {
        VisualElement menu = Menu();

        Assert.That(KernDropdownMenu.Apply(menu), Is.True);
        Assert.That(menu.Q<ScrollView>()!.mode, Is.EqualTo(ScrollViewMode.Vertical));
    }

    [Test]
    public void ItemAttached_SameMenuListBecomesVerticalOnly()
    {
        VisualElement menu = Menu();
        ScrollView list = menu.Q<ScrollView>()!;
        VisualElement item = list.contentContainer[0];

        Assert.That(KernDropdownMenu.Apply(item), Is.True);
        Assert.That(list.mode, Is.EqualTo(ScrollViewMode.Vertical));
    }

    [Test]
    public void AlreadyTrackedMenu_IsSkipped()
    {
        VisualElement menu = Menu();
        KernDropdownMenu.Apply(menu);

        Assert.That(KernDropdownMenu.Apply(menu), Is.False);
    }

    [Test]
    public void ElementOutsideMenu_IsIgnored()
    {
        var list = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
        var item = new VisualElement();
        list.Add(item);

        Assert.That(KernDropdownMenu.Apply(item), Is.False);
        Assert.That(list.mode, Is.EqualTo(ScrollViewMode.VerticalAndHorizontal));
    }
}
