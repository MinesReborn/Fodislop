#nullable enable

using Kern.UI.Windows;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Kern.Tests.UI;

/// <summary>
/// Сообщение сервера и вопрос про ссылку — поверх серверных окон при любом порядке
/// пакетов: окно, перерисованное следом (сервер шлёт MessageBox до CloseWindow +
/// OpenWindow), не закрывает диалог и его кнопку.
/// </summary>
[TestFixture]
public class DialogLayerTests
{
    // Корень панели с окном и диалогом, как их оставляет презентер: окно добавлено первым.
    private static (VisualElement Root, VisualElement Window, VisualElement Dialog) Layer()
    {
        var root = new VisualElement();
        var window = new VisualElement();
        var dialog = new VisualElement();
        root.Add(window);
        root.Add(dialog);
        return (root, window, dialog);
    }

    [Test]
    public void Window_RedrawnAfterDialog_StaysBehindIt()
    {
        (VisualElement root, VisualElement window, VisualElement dialog) = Layer();
        root.Remove(window);
        var redrawn = new VisualElement();
        root.Add(redrawn);

        DialogLayer.Raise(dialog);

        Assert.That(root[root.childCount - 1], Is.SameAs(dialog));
        Assert.That(root.childCount, Is.EqualTo(2));
    }

    [Test]
    public void Dialog_ShownOverEarlierWindow_IsLastChild()
    {
        // Оверлей создан раньше окна (первое сообщение сеанса) и остался в корне ниже него.
        var root = new VisualElement();
        var dialog = new VisualElement();
        var window = new VisualElement();
        root.Add(dialog);
        root.Add(window);

        DialogLayer.Raise(dialog);

        Assert.That(root[0], Is.SameAs(window));
        Assert.That(root[1], Is.SameAs(dialog));
    }

    [Test]
    public void AlreadyOnTop_IsNotMoved()
    {
        (VisualElement root, VisualElement window, VisualElement dialog) = Layer();

        DialogLayer.Raise(dialog);

        Assert.That(root[0], Is.SameAs(window));
        Assert.That(root[1], Is.SameAs(dialog));
    }

    [Test]
    public void DetachedOverlay_IsIgnored()
    {
        Assert.DoesNotThrow(() => DialogLayer.Raise(new VisualElement()));
    }
}
