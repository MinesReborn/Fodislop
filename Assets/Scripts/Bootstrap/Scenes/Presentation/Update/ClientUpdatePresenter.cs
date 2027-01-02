#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core;
using Kern.Core.Localization;
using Kern.Update;
using Kern.UI.Localization;
using Kern.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.Bootstrap.Scenes;

// Экран самообновления поверх любой сцены: та же постоянная панель, что и у
// загрузочного экрана. Обязательное обновление закрывает экран его обликом —
// знак, заголовок, строка моно, шкала. Необязательное — окно-карточка на
// затемнении: процент крупно, шкала, байты и скорость, кнопки; ввод под ней закрыт.
// Стили карточки — .upd-card и .upd-* в BootstrapLoadingScreen.uss.
public sealed class ClientUpdatePresenter : IClientUpdatePresenter, ILocalizableUI
{
    private const string CardClass = "upd-card";
    private const string CardScreenClass = "upd-card-screen";

    private readonly BootstrapLoadingScreen _loadingScreen;
    private readonly ILocalizationService _localization;

    private VisualElement? _overlay;
    private VisualElement? _dots;
    private VisualElement? _column;
    private Label? _title;
    private Label? _percent;
    private Label? _message;
    private VisualElement? _meter;
    private VisualElement? _fill;
    private Label? _detail;
    private VisualElement? _actions;

    public ClientUpdatePresenter(BootstrapLoadingScreen loadingScreen, ILocalizationService localization)
    {
        _loadingScreen = loadingScreen;
        _localization = localization;
        _localization.RegisterLocalizable(this);
    }

    public void Show(string message, float progress, string detail, IReadOnlyList<ClientUpdateAction> actions, bool fullscreen)
    {
        EnsureTree();
        BuildActions(actions);
        _title!.text = ClientUpdateText.Title(_localization);
        _message!.text = message;

        bool scaled = progress >= 0f;
        _percent!.text = Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f) + "%";
        _percent.style.display = scaled && !fullscreen ? DisplayStyle.Flex : DisplayStyle.None;
        _meter!.EnableInClassList("is-idle", !scaled);
        _fill!.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
        _detail!.text = detail;
        _detail.style.display = scaled && !fullscreen && detail.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;

        UIState.Show(_overlay);
        UIState.SetHidden(_dots, !fullscreen);
        _overlay!.pickingMode = PickingMode.Position;
        _overlay.EnableInClassList(CardScreenClass, !fullscreen);
        _column!.EnableInClassList(CardClass, !fullscreen);
    }

    public void Hide()
    {
        UIState.Hide(_overlay);
        if (_overlay != null)
        {
            _overlay.pickingMode = PickingMode.Ignore;
        }
    }

    public void ApplyLocalizedText()
    {
        if (_overlay != null)
        {
            UILocalizer.Apply(_overlay, _localization);
        }
    }

    // Дерево строится при первом показе: до этого загрузочный экран ещё не инициализирован,
    // и его корень очищается при инициализации.
    private void EnsureTree()
    {
        if (_overlay != null)
        {
            return;
        }

        VisualTreeAsset asset = Resources.Load<VisualTreeAsset>(ResourcePaths.BootstrapLoadingScreenUxml)
            ?? throw new InvalidOperationException(
                $"Required UI resource '{ResourcePaths.BootstrapLoadingScreenUxml}' was not found.");
        VisualElement tree = asset.CloneTree();
        tree.name = "ClientUpdateOverlay";
        tree.AddToClassList("ui-fullscreen");
        _loadingScreen.OverlayHost.Add(tree);
        UILocalizer.Apply(tree, _localization);

        _overlay = tree.Q<VisualElement>("BootstrapLoadingOverlay");
        _dots = tree.Q<VisualElement>(className: "screen-space__dots");
        _column = tree.Q<VisualElement>(className: "boot");
        _title = tree.Q<Label>(className: "boot-title");
        _meter = tree.Q<VisualElement>(name: "BootstrapLoadingMeter");
        _fill = tree.Q<VisualElement>(name: "BootstrapLoadingFill");

        // Исходная строка фазы загрузочного экрана узкая и однострочная: сообщения обновления переносятся.
        tree.Q<Label>(name: "BootstrapLoadingPhase")?.RemoveFromHierarchy();
        _percent = new Label();
        _percent.AddToClassList("upd-percent");
        _message = new Label();
        _message.AddToClassList("boot-phase");
        _message.style.whiteSpace = WhiteSpace.Normal;
        _message.style.marginTop = 10;
        _detail = new Label();
        _detail.AddToClassList("upd-detail");
        _actions = new VisualElement();
        _actions.AddToClassList("ui-actions-row");
        _actions.style.marginTop = 22;

        // Знак, заголовок, процент, сообщение, шкала, детали, кнопки.
        _column.Insert(2, _percent);
        _column.Insert(3, _message);
        _column.Add(_detail);
        _column.Add(_actions);
    }

    private void BuildActions(IReadOnlyList<ClientUpdateAction> actions)
    {
        EnsureTree();
        _actions!.Clear();
        for (int index = 0; index < actions.Count; index++)
        {
            var button = new Button(actions[index].Action) { text = actions[index].Label };
            button.AddToClassList("btn");
            button.style.marginLeft = index > 0 ? 12 : 0;
            _actions.Add(button);
        }

        if (_actions.childCount > 0)
        {
            _actions[0].AddToClassList("btn--primary");
        }
    }
}
