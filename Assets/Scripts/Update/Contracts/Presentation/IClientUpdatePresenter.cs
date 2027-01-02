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
    /// Показывает экран обновления. Блокирующий закрывает всё поле зрения
    /// (обязательное обновление); карточка — окно по центру, затемняющее игру и
    /// закрывающее ввод. Доля &lt; 0 — шкала и процент скрыты, читается только
    /// сообщение; строка деталей (байты и скорость) пустая — скрыта. Кнопки —
    /// слева направо.
    /// </summary>
    void Show(string message, float progress, string detail, IReadOnlyList<ClientUpdateAction> actions, bool fullscreen);

    void Hide();
}

/// <summary>Кнопка экрана обновления: подпись и действие по нажатию.</summary>
public readonly record struct ClientUpdateAction(string Label, Action Action);
