#nullable enable

// Тест редакторский: тема грузится через AssetDatabase (см. PacketInputAppearancePlayModeTests).
#if UNITY_EDITOR

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Kern.UI.Screens;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Kern.Tests.PlayMode;

/// <summary>
/// Контракт вида выпадающего списка пакета: поле — углубление со шевроном,
/// раскрытое меню — тёмный список в рамке (строки туманом, текущая костью,
/// под курсором белая) с одной вертикальной полосой прокрутки без дорожки.
/// В EditMode resolvedStyle не читается (прохода стилей нет), поэтому
/// проверка — PlayMode: панель на KernTheme, кадр на раскладку.
///
/// Раньше список выходил тёмными строками с чёрным текстом в белой рамке
/// rgb(240,240,240) темы Unity, снизу — белая горизонтальная полоса, справа
/// за рамкой — полупрозрачная лента дорожки.
///
/// Меню открывается настоящим GenericDropdownMenu.DropDown: движок крепит
/// его к корню панели, и KernDropdownMenu, подключённый к корню в
/// UIScreen.Bind, обязан перевести список меню в вертикальный режим.
/// </summary>
public sealed class PacketDropdownAppearancePlayModeTests
{
    private const string InputClass = "unity-base-popup-field__input";
    private const string ArrowClass = "unity-base-popup-field__arrow";
    private const string LabelClass = "unity-base-dropdown__label";
    private const string TrackerClass = "unity-base-slider__tracker";

    private static readonly Color s_mist = new(180f / 255f, 176f / 255f, 210f / 255f, 1f);
    private static readonly Color s_bone = new(216f / 255f, 213f / 255f, 238f / 255f, 1f);
    private static readonly Color s_wellSolid = new(10f / 255f, 9f / 255f, 15f / 255f, 1f);

    private PanelSettings _panel = null!;
    private GameObject _host = null!;
    private UIDocument _document = null!;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        _panel = ScriptableObject.CreateInstance<PanelSettings>();
        // В Unity 6 свойства theme больше нет — тему назначает themeStyleSheet.
        _panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/UI/Toolkit/Themes/Kern/KernTheme.tss");
        Assert.That(_panel.themeStyleSheet, Is.Not.Null, "KernTheme.tss обязан грузиться: без темы контракт вида бессмыслен");

        _host = new GameObject("PacketDropdownAppearance");
        _document = _host.AddComponent<UIDocument>();
        _document.panelSettings = _panel;
        yield return null;
        // Как в игре: корень панели получает KernDropdownMenu вместе с классами раскладки.
        UIScreen.Bind(_document, null);
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        UIScreen.Unbind(_document);
        if (_host != null)
        {
            Object.Destroy(_host);
        }

        if (_panel != null)
        {
            Object.Destroy(_panel);
        }

        yield return null;
    }

    [UnityTest]
    public IEnumerator Field_InKernWindow_IsWellWithVectorChevron()
    {
        DropdownField field = AddField();
        yield return null;

        VisualElement? input = field.Q(className: InputClass);
        Assert.That(input, Is.Not.Null, "у DropdownField обязан быть unity-base-popup-field__input — класс-структура Unity 6");
        Assert.That(IsLight(input!.resolvedStyle.backgroundColor), Is.False,
            "поле списка обязано быть углублением, а не серой плашкой темы Unity");
        Assert.That(input.resolvedStyle.color, Is.EqualTo(s_bone).Within(0.02f),
            "текст поля — кость, гарнитура наследуется окном");

        // Стрелку темы заменяет шеврон KernVector: значок темы скрыт.
        Assert.That(field.Q(className: ArrowClass)!.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
    }

    [UnityTest]
    public IEnumerator OpenedMenu_ScrollsVerticallyOnly_WithoutTrackBackground()
    {
        DropdownField field = AddField();
        yield return null;

        var menu = new GenericDropdownMenu();
        menu.AddItem("Защита от слязи", true, static () => { });
        menu.AddItem("Добыча зелёных", false, static () => { });
        menu.DropDown(field.worldBound, field, DropdownMenuSizeMode.Fixed);
        yield return null;
        yield return null;

        ScrollView list = menu.contentContainer.GetFirstAncestorOfType<ScrollView>();
        Assert.That(list, Is.Not.Null, "список меню — ScrollView движка");
        Assert.That(list!.mode, Is.EqualTo(ScrollViewMode.Vertical),
            "меню прокручивается только вниз: горизонтальная полоса снизу списка — дефект");
        Assert.That(list.horizontalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None),
            "горизонтальная полоса списка меню не показывается");
        Assert.That(list.verticalScroller.resolvedStyle.width, Is.EqualTo(8f).Within(0.5f),
            "вертикальная полоса — 8 px, как в окнах пакета");

        VisualElement? tracker = list.verticalScroller.Q(className: TrackerClass);
        Assert.That(tracker, Is.Not.Null, "у полосы обязан быть unity-base-slider__tracker — класс-структура Unity 6");
        Assert.That(tracker!.resolvedStyle.backgroundColor.a, Is.Zero,
            "дорожка полосы прозрачна: полупрозрачная лента читалась как подложка поверх окна");
    }

    [UnityTest]
    public IEnumerator OpenedMenu_IsDarkFrame_WithMistRowsAndBoneCurrent()
    {
        DropdownField field = AddField();
        yield return null;

        // Режим тот же, что выбирает само поле (DropDown с anchored: True устарел).
        var menu = new GenericDropdownMenu();
        menu.AddItem("Защита от слязи", true, static () => { });
        menu.AddItem("Добыча зелёных", false, static () => { });
        menu.DropDown(field.worldBound, field, DropdownMenuSizeMode.Fixed);
        yield return null;

        ScrollView list = menu.contentContainer.GetFirstAncestorOfType<ScrollView>()!;
        VisualElement frame = list.parent!;
        Assert.That(IsLight(frame.resolvedStyle.backgroundColor), Is.False,
            "рамка меню — тёмная: белая rgb(240,240,240) — стандартная тема Unity, правила скина не матчатся");
        Assert.That(frame.resolvedStyle.backgroundColor, Is.EqualTo(s_wellSolid).Within(0.02f));

        List<Label> labels = menu.contentContainer.Query<Label>(className: LabelClass).ToList();
        Assert.That(labels, Has.Count.EqualTo(2));
        Assert.That(labels[0].resolvedStyle.color, Is.EqualTo(s_bone).Within(0.02f),
            "текущая строка — кость");
        Assert.That(labels[1].resolvedStyle.color, Is.EqualTo(s_mist).Within(0.02f),
            "строка списка — туман, а не чёрный rgb(27,27,27) темы Unity");

        // Белую строку под курсором (правило :hover) отсюда не проверить:
        // псевдосостояние наведения движок держит внутри.
    }

    // Поле — как в окнах пакета: внутри рамки со скином окна (класс вешает ServerWindowPresenter).
    private DropdownField AddField()
    {
        var field = new DropdownField(new List<string> { "Защита от слязи", "Добыча зелёных" }, 0);
        var frame = new VisualElement();
        frame.AddToClassList("packet-window--kern");
        frame.Add(field);
        _document.rootVisualElement.Add(frame);
        return field;
    }

    private static bool IsLight(Color color) =>
        color.a > 0.5f && color.r > 0.85f && color.g > 0.85f && color.b > 0.85f;
}
#endif
