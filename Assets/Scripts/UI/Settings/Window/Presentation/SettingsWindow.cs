#nullable enable

using System;
using System.Collections.Generic;
using Kern.Audio;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.Rendering.Display;
using Kern.UI.Localization;
using Kern.UI.Sound;
using Kern.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Settings;

// Окно настроек — одно на меню и игру (макет visual/kern-ui #settingsDialog). Собирается в корень документа
// поверх экрана; вкладки «Графика», «Звук», «Интерфейс», «Управление». Всё применяется сразу.
// При смене языка окно пересобирается целиком с той же вкладкой (реестр ILocalizableUI).
internal sealed class SettingsWindow : ILocalizableUI, IDisposable
{
    private static readonly string[] s_tabNames =
    {
        "SettingsTabGraphics",
        "SettingsTabAudio",
        "SettingsTabInterface",
        "SettingsTabControls",
    };

    private static readonly string[] s_pageNames =
    {
        "SettingsPageGraphics",
        "SettingsPageAudio",
        "SettingsPageInterface",
        "SettingsPageControls",
    };

    private readonly UIDocument _doc;
    private readonly VisualElement _root;
    private readonly IClientConfigManager _config;
    private readonly IAudioSystem _audio;
    private readonly UISoundPlayer _uiSound;
    private readonly DisplayManager _display;
    private readonly ISettingsApply _apply;
    private readonly ILocalizationService _loc;
    private readonly Action<bool> _setCapturing;
    private readonly IPlayerStats? _stats;
    private readonly List<Action> _refreshers = new();

    private TemplateContainer? _tree;
    private VisualElement? _layer;
    private Button[] _tabs = Array.Empty<Button>();
    private VisualElement[] _pages = Array.Empty<VisualElement>();
    private ScrollView? _body;
    private int _tab;

    public SettingsWindow(
        UIDocument doc,
        VisualElement root,
        IClientConfigManager config,
        IAudioSystem audio,
        UISoundPlayer uiSound,
        DisplayManager display,
        ISettingsApply apply,
        ILocalizationService loc,
        IPlayerStats? stats,
        Action<bool> setCapturing)
    {
        _doc = doc;
        _root = root;
        _config = config;
        _audio = audio;
        _uiSound = uiSound;
        _display = display;
        _apply = apply;
        _loc = loc;
        _stats = stats;
        // Перехват клавиш (назначение клавиши, калибровка) виден и окну: меню не закрывает настройки по Escape,
        // пока клавиши принадлежат перехвату
        _setCapturing = capturing =>
        {
            IsCapturing = capturing;
            setCapturing(capturing);
        };
        // Реестр сразу вызывает ApplyLocalizedText — первая сборка — и повторяет его на каждой смене языка
        _loc.RegisterLocalizable(this);
    }

    public event Action? Closed;

    public bool IsOpen { get; private set; }

    public bool IsCapturing { get; private set; }

    public void Open()
    {
        foreach (Action refresh in new List<Action>(_refreshers))
        {
            refresh();
        }

        _tree?.BringToFront();
        if (_closing)
        {
            // Повторное открытие посреди закрытия: доигрывающий твин гасим,
            // стили вернёт StartOpenReveal своим стартовым состоянием.
            _closeTween?.Pause();
            _closing = false;
        }

        UIState.SetHidden(_layer!, false);
        if (_body != null)
        {
            _body.scrollOffset = Vector2.zero; // макет: open() сбрасывает скролл мгновенно
        }

        _scrollTarget = Vector2.zero;
        StartOpenReveal();
        IsOpen = true;
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        _setCapturing(false);
        Closed?.Invoke();
        StartCloseCollapse();
    }

    public void Dispose()
    {
        _loc.UnregisterLocalizable(this);
        _tree?.RemoveFromHierarchy();
        _tree = null;
    }

    private void Build()
    {
        // Scheduled items привязаны к элементам прежнего дерева: при пересборке
        // (смена языка) ссылки обнуляются, новые создадутся лениво на новом дереве.
        _scrollTween = null;
        _resetTween = null;
        _revealTween = null;
        _closeTween = null;
        VisualTreeAsset template = Resources.Load<VisualTreeAsset>(ResourcePaths.SettingsWindowUxml)
            ?? throw new InvalidOperationException($"[Settings] Resources/{ResourcePaths.SettingsWindowUxml}.uxml is required.");
        _tree = template.Instantiate();
        _tree.AddToClassList("ui-fullscreen");
        _tree.pickingMode = PickingMode.Ignore;
        _layer = Require<VisualElement>(_tree, "SettingsLayer");
        _body = Require<ScrollView>(_tree, "SettingsBody");
        _body.RegisterCallback<WheelEvent>(OnBodyWheel, TrickleDown.TrickleDown);
        _tabs = Array.ConvertAll(s_tabNames, name => Require<Button>(_tree, name));
        _pages = Array.ConvertAll(s_pageNames, name => Require<VisualElement>(_tree, name));
        for (int i = 0; i < _tabs.Length; i++)
        {
            int index = i;
            _tabs[i].focusable = false;
            _tabs[i].clicked += () => ShowTab(index);
        }

        Require<Button>(_tree, "SettingsClose").clicked += Close;
        // Клик по затемнению вокруг окна закрывает его, как в макете
        _layer.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.target == _layer)
            {
                Close();
            }
        });

        _refreshers.Clear();
        new SettingsGraphicsPage(_doc, _config, _display, _apply, _refreshers, _loc, _stats, _setCapturing).Build(_pages[0]);
        new SettingsAudioPage(_config, _audio, _refreshers, _loc).Build(_pages[1]);
        new SettingsInterfacePage(_doc, _config, _apply, _refreshers, _loc).Build(_pages[2]);
        new SettingsControlsPage(_doc, _config, _refreshers, _loc, _setCapturing, _uiSound).Build(_pages[3]);

        _tree.Localize(_loc);
        _root.Add(_tree);
        ShowTab(_tab);
        UIState.SetHidden(_layer, !IsOpen);
    }

    public void ApplyLocalizedText()
    {
        _tree?.RemoveFromHierarchy();
        Build();
        if (IsOpen)
        {
            Open();
        }
    }

    // ── Открытие: твин по motion.css макета — плита разворачивается по
    // вертикали из линии (--dur, ease-out, origin центр), слой проявляется
    // попутно, содержимое «растворяется» следом (--dur-fast linear). Код
    // вместо USS-переходов: рамочный entering-трюк не успевал за кадром
    // показа — окно мигало готовым видом, потом играло анимацию.
    private const float RevealExpandSeconds = 0.3f;        // разворот плиты из линии
    private const float RevealContentSeconds = 0.12f;      // проявление контента
    private const float RevealContentDelaySeconds = 0.3f;  // контент после разворота
    private const float StartScaleY = 0.02f;
    private IVisualElementScheduledItem? _revealTween;
    private double _revealStart;

    // ── Закрытие — реверс открытия: контент уходит (--dur linear, реверс
    // проявления), затем плита схлопывается в линию (--dur, ease-in — реверс
    // ease-out) и только потом слой прячется. Логика (флаги, пауза, звук)
    // срабатывает сразу; анимация доигрывает поверх.
    private const float CloseContentSeconds = 0.12f;
    private const float CloseCollapseSeconds = 0.3f;
    private bool _closing;
    private IVisualElementScheduledItem? _closeTween;
    private double _closeStart;

    private void StartCloseCollapse()
    {
        VisualElement? panel = Panel;
        if (_layer == null || panel == null)
        {
            UIState.SetHidden(_layer, true);
            ResetRevealStyles();
            return;
        }

        _closing = true;
        _revealTween?.Pause();
        _closeStart = Time.realtimeSinceStartupAsDouble;
        // Один item на элемент: создаётся при первом закрытии, дальше
        // переиспользуется через Resume() — приостановленные items иначе
        // копятся в планировщике элемента (см. OnBodyWheel).
        if (_closeTween == null)
        {
            _closeTween = _layer.schedule.Execute(OnCloseTick).Every(16);
        }
        else
        {
            _closeTween.Resume();
        }
    }

    private void OnCloseTick()
    {
        VisualElement? panel = Panel;
        if (_layer == null || panel == null)
        {
            _closeTween!.Pause();
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        float contentK = Mathf.Clamp01((float)((now - _closeStart) / CloseContentSeconds));
        foreach (VisualElement child in panel.Children())
        {
            child.style.opacity = 1f - contentK;
        }

        if (contentK < 1f)
        {
            return;
        }

        float collapseK = Mathf.Clamp01((float)((now - _closeStart - CloseContentSeconds) / CloseCollapseSeconds));
        float eased = collapseK * collapseK * collapseK; // ease-in — реверс ease-out
        _layer!.style.opacity = 1f - collapseK;
        panel.style.scale = new Scale(new Vector2(1f, 1f - (1f - StartScaleY) * eased));
        if (collapseK >= 1f)
        {
            FinishClose();
        }
    }

    private void FinishClose()
    {
        _closeTween?.Pause();
        _closing = false;
        UIState.SetHidden(_layer, true);
        ResetRevealStyles();
    }

    private VisualElement? Panel => _layer?.Q<VisualElement>(className: "panel");

    private void StartOpenReveal()
    {
        VisualElement? panel = Panel;
        if (_layer == null || panel == null)
        {
            return;
        }

        _revealStart = Time.realtimeSinceStartupAsDouble;
        // Стартовое состояние ставится в тот же кадр, что и показ: окно не
        // мигает готовым видом, а сразу начинает разворот из линии.
        _layer.style.opacity = 0f;
        panel.style.scale = new Scale(new Vector2(1f, StartScaleY));
        foreach (VisualElement child in panel.Children())
        {
            child.style.opacity = 0f;
        }

        if (_revealTween == null)
        {
            _revealTween = _layer.schedule.Execute(OnRevealTick).Every(16);
        }
        else
        {
            _revealTween.Resume();
        }
    }

    private void OnRevealTick()
    {
        VisualElement? panel = Panel;
        if (_layer == null || panel == null)
        {
            _revealTween!.Pause();
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        float expandK = Mathf.Clamp01((float)((now - _revealStart) / RevealExpandSeconds));
        float eased = 1f - (1f - expandK) * (1f - expandK) * (1f - expandK); // ease-out cubic
        // Слой обгоняет плиту: полная непрозрачность к 40% разворота — окно
        // читаемо раньше, чем доезжает геометрия.
        _layer!.style.opacity = Mathf.Clamp01(expandK * 2.5f);
        panel.style.scale = new Scale(new Vector2(1f, StartScaleY + (1f - StartScaleY) * eased));

        float contentK = Mathf.Clamp01((float)((now - _revealStart - RevealContentDelaySeconds) / RevealContentSeconds));
        foreach (VisualElement child in panel.Children())
        {
            child.style.opacity = contentK;
        }

        if (expandK >= 1f && contentK >= 1f)
        {
            _revealTween!.Pause();
        }
    }

    private void ResetRevealStyles()
    {
        _revealTween?.Pause();
        if (_layer != null)
        {
            _layer.style.opacity = 1f;
        }

        if (Panel is { } panel)
        {
            panel.style.scale = new Scale(Vector2.one);
            foreach (VisualElement child in panel.Children())
            {
                child.style.opacity = 1f;
            }
        }
    }

    // ── Плавный скролл колесика: шаги колеса копятся в цель, offset доезжает
    // до неё экспоненциально — без резких прыжков. Твин — один переиспользуемый
    // item (Resume/Pause): schedule.Execute на каждое событие копил бы
    // приостановленные items в планировщике элемента.
    private const float WheelStepPixels = 38f;
    private const float WheelApproachPerSecond = 12f;
    private Vector2 _scrollTarget;
    private Vector2 _scrollFrom;
    private double _scrollStart;
    private IVisualElementScheduledItem? _scrollTween;

    private void OnBodyWheel(WheelEvent evt)
    {
        if (_body == null)
        {
            return;
        }

        evt.StopPropagation();
        Vector2 maxOffset = new Vector2(
            Mathf.Max(0f, _body.contentContainer.layout.width - _body.layout.width),
            Mathf.Max(0f, _body.contentContainer.layout.height - _body.layout.height));
        // Цель копит шаги от фактического положения: после скроллбара, тача
        // или клавиатуры offset уезжает от цели — иначе первое же движение
        // колеса дёргало бы страницу к устаревшей цели.
        if (_scrollTween == null || !_scrollTween.isActive)
        {
            _scrollTarget = _body.scrollOffset;
        }

        _scrollTarget = new Vector2(
            Mathf.Clamp(_scrollTarget.x + evt.delta.x * WheelStepPixels, 0f, maxOffset.x),
            Mathf.Clamp(_scrollTarget.y + evt.delta.y * WheelStepPixels, 0f, maxOffset.y));

        _scrollStart = Time.realtimeSinceStartupAsDouble;
        _scrollFrom = _body.scrollOffset;
        if (_scrollTween == null)
        {
            _scrollTween = _body.schedule.Execute(OnScrollTick).Every(16);
        }
        else
        {
            _scrollTween.Resume();
        }
    }

    private void OnScrollTick()
    {
        if (_body == null)
        {
            _scrollTween!.Pause();
            return;
        }

        float blend = 1f - Mathf.Exp((float)((Time.realtimeSinceStartupAsDouble - _scrollStart) * -WheelApproachPerSecond));
        _body.scrollOffset = Vector2.LerpUnclamped(_scrollFrom, _scrollTarget, blend);
        if ((_body.scrollOffset - _scrollTarget).sqrMagnitude < 0.01f)
        {
            _body.scrollOffset = _scrollTarget;
            _scrollTween!.Pause();
        }
    }

    private void ShowTab(int index)
    {
        _tab = index;
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].EnableInClassList("is-on", i == index);
            _tabs[i].EnableInClassList("is-on", i == index);
        }

        SmoothScrollReset();
    }

    // Смена вкладки сбрасывает скролл страницы плавно (--dur, ease-out): резкий
    // прыжок оголяет смену контента. Макет сбрасывает мгновенно (scrollTop = 0),
    // здесь это единственное движение, поэтому длительность берём из --dur.
    private const float ScrollResetSeconds = 0.12f;
    private IVisualElementScheduledItem? _resetTween;
    private float _resetFromY;
    private double _resetStart;

    private void SmoothScrollReset()
    {
        if (_body == null)
        {
            return;
        }

        _scrollTween?.Pause();
        _scrollTarget = Vector2.zero;
        _resetFromY = _body.scrollOffset.y;
        if (_resetFromY <= 0f)
        {
            _body.scrollOffset = Vector2.zero;
            return;
        }

        _resetStart = Time.realtimeSinceStartupAsDouble;
        if (_resetTween == null)
        {
            _resetTween = _body.schedule.Execute(OnResetTick).Every(16);
        }
        else
        {
            _resetTween.Resume();
        }
    }

    private void OnResetTick()
    {
        if (_body == null)
        {
            _resetTween!.Pause();
            return;
        }

        float k = Mathf.Clamp01((float)((Time.realtimeSinceStartupAsDouble - _resetStart) / ScrollResetSeconds));
        float eased = 1f - (1f - k) * (1f - k); // ease-out cubic
        _body.scrollOffset = new Vector2(0f, Mathf.Lerp(_resetFromY, 0f, eased));
        if (k >= 1f)
        {
            _resetTween!.Pause();
        }
    }

    private static T Require<T>(VisualElement tree, string name)
        where T : VisualElement =>
        tree.Q<T>(name) ?? throw new InvalidOperationException($"[Settings] {name} is missing from SettingsWindow.uxml.");
}
