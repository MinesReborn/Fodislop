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
// загрузочного экрана, и его же облик — знак, заголовок, строка моно, шкала.
// Обязательное обновление закрывает экран целиком; фоновый вопрос — карточка
// по центру, игра под ней работает.
public sealed class ClientUpdatePresenter : IClientUpdatePresenter, ILocalizableUI
{
    // Фон карточки и сетки экрана — как у загрузочной камеры (BootstrapLifetimeScope.BindApplicationCamera).
    private static readonly Color s_backdrop = new(0.012f, 0.018f, 0.032f, 0.92f);
    private readonly BootstrapLoadingScreen _loadingScreen;
    private readonly ILocalizationService _localization;

    private VisualElement? _overlay;
    private VisualElement? _dots;
    private VisualElement? _column;
    private Label? _title;
    private Label? _message;
    private VisualElement? _meter;
    private VisualElement? _fill;
    private VisualElement? _actions;

    public ClientUpdatePresenter(BootstrapLoadingScreen loadingScreen, ILocalizationService localization)
    {
        _loadingScreen = loadingScreen;
        _localization = localization;
        _localization.RegisterLocalizable(this);
    }

    public void ShowProgress(string message, float progress)
    {
        BuildActions(Array.Empty<ClientUpdateAction>());
        SetMessage(ClientUpdateText.Title(_localization), message);
        _meter!.EnableInClassList("is-idle", progress < 0f);
        _fill!.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
        Show(blocking: true);
    }

    public void ShowActions(string message, IReadOnlyList<ClientUpdateAction> actions, bool blocking)
    {
        BuildActions(actions);
        SetMessage(ClientUpdateText.Title(_localization), message);
        _meter!.EnableInClassList("is-idle", true);
        _fill!.style.width = Length.Percent(0f);
        Show(blocking);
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
        _message = new Label();
        _message.AddToClassList("boot-phase");
        _message.style.whiteSpace = WhiteSpace.Normal;
        _message.style.marginTop = 14;
        _actions = new VisualElement();
        _actions.AddToClassList("ui-actions-row");
        _actions.style.marginTop = 22;
        _column.Add(_message);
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

    private void SetMessage(string title, string message)
    {
        EnsureTree();
        _title!.text = title;
        _message!.text = message;
        UIState.Show(_overlay);
    }

    private void Show(bool blocking)
    {
        UIState.Show(_overlay);
        UIState.SetHidden(_dots, !blocking);
        _overlay!.pickingMode = blocking ? PickingMode.Position : PickingMode.Ignore;
        _column!.style.backgroundColor = blocking ? StyleKeyword.Undefined : s_backdrop;
        _column.style.paddingLeft = _column.style.paddingRight = blocking ? StyleKeyword.Undefined : 24;
        _column.style.paddingTop = _column.style.paddingBottom = blocking ? StyleKeyword.Undefined : 20;
    }
}
