#nullable enable

using System;
using System.Collections.Generic;

namespace Kern.Update;

/// <summary>
/// Экран самообновления клиента. Окно живёт на постоянной панели приложения и
/// показывается поверх любой сцены; тексты приходят уже локализованными.
/// </summary>
public interface IClientUpdatePresenter
{
    /// <summary>
    /// Блокирующий экран с шкалой. Доля &lt; 0 — шкала скрыта, читается только
    /// сообщение.
    /// </summary>
    void ShowProgress(string message, float progress);

    /// <summary>
    /// Сообщение с кнопками, действия в порядке слева направо. Блокирующее
    /// окно закрывает экран; неблокирующее — карточка поверх игры, ввод под
    /// ней работает.
    /// </summary>
    void ShowActions(string message, IReadOnlyList<ClientUpdateAction> actions, bool blocking);

    void Hide();
}

/// <summary>Кнопка экрана обновления: подпись и действие по нажатию.</summary>
public readonly record struct ClientUpdateAction(string Label, Action Action);
