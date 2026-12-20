#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Controls;

/// <summary>Пункт контекстного меню.</summary>
public readonly record struct ContextMenuItem(string Label, Action Action, bool IsDanger = false);

/// <summary>
/// Контекстное меню у курсора (макет systems.css .kmenu): колодец, рамка вторичного текста,
/// строки 32 px, наведение — поле под курсором. Открывается у точки панели, закрывается кликом
/// мимо, Esc или выбором пункта. Вид — Kern.uss (.kmenu, .kmenu-item).
/// </summary>
public sealed class KernContextMenu
{
    private const float Margin = 8f;

    private readonly VisualElement _root;
    private VisualElement? _menu;
    private VisualElement? _catcher;

    public KernContextMenu(VisualElement root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
    }

    public bool IsOpen => _menu != null;

    /// <summary>Открывает меню с пунктами у точки (координаты панели).</summary>
    public void Open(Vector2 panelPosition, IReadOnlyList<ContextMenuItem> items)
    {
        Close();
        if (items.Count == 0)
        {
            return;
        }

        // Ловушка клика мимо: прозрачный слой на всю панель под меню.
        var catcher = new VisualElement { name = "KernContextMenuCatcher", pickingMode = PickingMode.Position };
        catcher.style.position = Position.Absolute;
        catcher.style.left = 0f;
        catcher.style.top = 0f;
        catcher.style.right = 0f;
        catcher.style.bottom = 0f;
        catcher.RegisterCallback<PointerDownEvent>(evt =>
        {
            evt.StopPropagation();
            Close();
        });
        catcher.RegisterCallback<WheelEvent>(evt => evt.StopPropagation());

        var menu = new VisualElement { name = "KernContextMenu", pickingMode = PickingMode.Position };
        menu.AddToClassList("kmenu");
        menu.style.position = Position.Absolute;
        foreach (ContextMenuItem item in items)
        {
            var row = new Button { text = item.Label, pickingMode = PickingMode.Position };
            row.AddToClassList("kmenu-item");
            if (item.IsDanger)
            {
                row.AddToClassList("is-danger");
            }

            Action action = item.Action;
            row.clicked += () =>
            {
                Close();
                action();
            };
            menu.Add(row);
        }

        _root.Add(catcher);
        _root.Add(menu);
        _catcher = catcher;
        _menu = menu;

        // Размеры известны после раскладки: меню ставится у курсора и не выходит за панель.
        menu.RegisterCallbackOnce<GeometryChangedEvent>(_ => Place(menu, panelPosition));
    }

    public void Close()
    {
        if (_menu == null)
        {
            return;
        }

        _menu.RemoveFromHierarchy();
        _catcher?.RemoveFromHierarchy();
        _menu = null;
        _catcher = null;
    }

    // Меню ставится у курсора; у края панели — с отступом, чтобы не выйти за неё.
    private void Place(VisualElement menu, Vector2 panelPosition)
    {
        Rect rootRect = _root.contentRect;
        Rect menuRect = menu.layout;
        if (menuRect.width <= 0f || menuRect.height <= 0f)
        {
            return;
        }

        float x = Mathf.Clamp(panelPosition.x, Margin, Mathf.Max(Margin, rootRect.width - menuRect.width - Margin));
        float y = Mathf.Clamp(panelPosition.y, Margin, Mathf.Max(Margin, rootRect.height - menuRect.height - Margin));
        menu.style.left = x;
        menu.style.top = y;
    }
}
