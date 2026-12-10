#nullable enable

using System;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Settings;

internal static class PauseMenuConfirmation
{
    /// <summary>
    /// Клиентское окно подтверждения сброса управления до первоначального.
    /// Сам сброс выполняет вызывающий в onConfirmed — после нажатия кнопки
    /// подтверждения; «Отмена» просто закрывает оверлей.
    /// </summary>
    public static VisualElement ConfirmResetControls(UIDocument doc, Action onConfirmed, ILocalizationService loc)
    {
        return PauseMenuUIFactory.ShowConfirmation(
            doc,
            loc.Get("settings.controls.reset_confirm_title"),
            loc.Get("settings.controls.reset_confirm_msg"),
            loc.Get("settings.controls.reset_confirm_btn"),
            onConfirmed,
            loc);
    }

    /// <summary>
    /// Клиентское окно подтверждения сброса авторизации: сервер аннулирует
    /// ключ сессии и кикает — следующий вход только по паролю. Сам сброс
    /// выполняет вызывающий в onConfirmed.
    /// </summary>
    public static VisualElement ConfirmAuthReset(UIDocument doc, Action onConfirmed, ILocalizationService loc)
    {
        return PauseMenuUIFactory.ShowConfirmation(
            doc,
            loc.Get("pause.reset_auth_confirm_title"),
            loc.Get("pause.reset_auth_confirm_msg"),
            loc.Get("pause.reset_auth_confirm_btn"),
            onConfirmed,
            loc);
    }
}
