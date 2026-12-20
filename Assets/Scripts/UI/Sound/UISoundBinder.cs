#nullable enable

using System;
using UnityEngine.UIElements;
using VContainer.Unity;

namespace Kern.UI.Sound;

/// <summary>
/// Глобальный хук UI-звуков: trickle-down колбэк наведения и нажатия вешается
/// на верхний уровень панели (panel.visualTree — общий для всех UIDocument с
/// одной PanelSettings), поэтому звуки получают все кнопки и тумблеры меню,
/// HUD, паузы, настроек и серверных окон без правки каждого
/// clicked/RegisterCallback. Живёт в скоупе сцены: колбэки снимаются в
/// Dispose вместе со сценой, чтобы панель не копила их между переходами.
/// </summary>
public sealed class UISoundBinder : IStartable, IDisposable
{
    // Класс-отключение: контрол внутри цепочки с no-sfx молчит (кастомные
    // нажимаемые слои, где звук выражен иначе).
    private const string NoSfxClass = "no-sfx";

    // Пункты выпадающих списков: попап GenericDropdownMenu не является Button —
    // звуки наведения и выбора навешиваются по классу пункта меню. Unity 6
    // строит семейство unity-base-dropdown; unity-base-popup-field — прежние
    // версии, оставлено для совместимости.
    private const string DropdownItemClass = "unity-base-dropdown__item";
    private const string LegacyDropdownItemClass = "unity-base-popup-field__item";

    // Особые кнопки: свой звук вместо обычного клика («Играть», «Выход»).
    private const string CelebrateClass = "sfx-celebrate";

    private readonly UIDocument _document;
    private readonly UISoundPlayer _sounds;

    private readonly EventCallback<PointerOverEvent> _onPointerOver;
    private readonly EventCallback<PointerDownEvent> _onPointerDown;
    private readonly EventCallback<ChangeEvent<float>> _onSliderChanged;
    private VisualElement? _hookRoot;
    private VisualElement? _lastHoverControl;

    public UISoundBinder(UIDocument document, UISoundPlayer sounds)
    {
        _document = document;
        _sounds = sounds;
        _onPointerOver = HandlePointerOver;
        _onPointerDown = HandlePointerDown;
        _onSliderChanged = HandleSliderChanged;
    }

    public void Start()
    {
        IPanel? panel = _document.rootVisualElement?.panel;
        if (panel == null)
        {
            return;
        }

        _hookRoot = panel.visualTree;
        _hookRoot.RegisterCallback(_onPointerOver, TrickleDown.TrickleDown);
        _hookRoot.RegisterCallback(_onPointerDown, TrickleDown.TrickleDown);
        // ChangeEvent всплывает: слайдеры тикают на каждое изменение значения.
        _hookRoot.RegisterCallback(_onSliderChanged);
    }

    public void Dispose()
    {
        if (_hookRoot == null)
        {
            return;
        }

        _hookRoot.UnregisterCallback(_onPointerOver, TrickleDown.TrickleDown);
        _hookRoot.UnregisterCallback(_onPointerDown, TrickleDown.TrickleDown);
        _hookRoot.UnregisterCallback(_onSliderChanged);
        _hookRoot = null;
        _lastHoverControl = null;
    }

    private void HandlePointerOver(PointerOverEvent evt)
    {
        // PointerEnter здесь не годится: он не участвуют в propagation и с
        // корня панели не виден. Over стреляет на каждом элементе под
        // курсором (фон кнопки → иконка → подпись), поэтому контрол
        // разрешается поиском вверх по иерархии и дедуплицируется с
        // предыдущей целью: один звук на вход в контрол; уход на пустое
        // место сбрасывает дедупликацию — повторный вход снова звучит.
        if (FindInteractive(evt.target as VisualElement) is not (VisualElement control, bool silenced))
        {
            _lastHoverControl = null;
            return;
        }

        if (ReferenceEquals(control, _lastHoverControl))
        {
            return;
        }

        _lastHoverControl = control;
        if (!silenced)
        {
            _sounds.PlayHover();
        }
    }

    private void HandlePointerDown(PointerDownEvent evt)
    {
        // Клик таргетится во внутренние элементы контролов (у тумблера это
        // unity-toggle__input), поэтому интерактивный контрол ищется вверх по
        // иерархии, а не только сам evt.target.
        if (FindInteractive(evt.target as VisualElement) is not (VisualElement control, bool silenced) || silenced)
        {
            return;
        }

        // Тумблер проверяется раньше Button. Клик меняет значение на
        // противоположное, поэтому звук выбирается по инвертированному
        // текущему значению: trickle-down на панели отрабатывает раньше
        // обработки самого тумблера, и value здесь ещё старое.
        switch (control)
        {
            case Toggle toggle:
                _sounds.PlayToggle(!toggle.value);
                break;
            case DropdownField:
                // Клик по полю раскрывает список: свип вместо обычного клика
                // и анимация появления контейнера меню.
                _sounds.PlayDropdown();
                if (_hookRoot != null)
                {
                    UIDropdownReveal.Play(_hookRoot);
                }

                break;
            default:
                // Особые кнопки — свой звук вместо обычного клика.
                if (control.ClassListContains(CelebrateClass))
                {
                    _sounds.PlayCelebrate();
                    break;
                }

                // Кнопки и пункты раскрытого списка.
                _sounds.PlayClick();
                break;
        }
    }

    private void HandleSliderChanged(ChangeEvent<float> evt)
    {
        // Тап на каждое изменение ползунка: событие всплывает от бегунка,
        // сам Slider ищется вверх по иерархии. Программные установки
        // (SetValueWithoutNotify) ChangeEvent не поднимают — звучат только
        // пользовательские изменения; кулдаун hover в UISoundPlayer превращает
        // непрерывное перетаскивание в тихую трещотку.
        if (FindSlider(evt.target as VisualElement) == null)
        {
            return;
        }

        _sounds.PlayHover();
    }

    private static Slider? FindSlider(VisualElement? element)
    {
        bool silenced = false;
        for (VisualElement? current = element; current != null; current = current.parent)
        {
            if (current.ClassListContains(NoSfxClass))
            {
                silenced = true;
            }

            if (current is Slider slider)
            {
                // Полоса прокрутки — тоже Slider (внутри Scroller): её значение
                // синхронизируется с scrollOffset и стреляет ChangeEvent на
                // каждый кадр скролла — факт скролла, не ползунок: молчим.
                // Настоящие ползунки контента (внутри ScrollView, но не внутри
                // Scroller) звучат как раньше.
                return silenced || InsideScrollerBar(slider) ? null : slider;
            }
        }

        return null;
    }

    private static bool InsideScrollerBar(VisualElement element)
    {
        for (VisualElement? node = element.parent; node != null; node = node.parent)
        {
            if (node is Scroller)
            {
                return true;
            }
        }

        return false;
    }

    private static (VisualElement Control, bool Silenced)? FindInteractive(VisualElement? element)
    {
        bool silenced = false;
        for (VisualElement? current = element; current != null; current = current.parent)
        {
            if (current.ClassListContains(NoSfxClass))
            {
                silenced = true;
            }

            if (current is Button || current is Toggle || current is DropdownField ||
                current.ClassListContains(DropdownItemClass) ||
                current.ClassListContains(LegacyDropdownItemClass))
            {
                return (current, silenced);
            }
        }

        return null;
    }
}
