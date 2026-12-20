#nullable enable

using Kern.Audio.Core;
using Kern.Core.Interfaces;
using UnityEngine;

namespace Kern.UI.Sound;

/// <summary>
/// Проигрывание клиентских UI-звуков (наведение, клик, тумблер) через шину
/// bus:/ui FMOD. События event:/ui/* описаны в FMOD-проекте KernAudio и
/// приезжают в Master.bank; до готовности банков и при деградации аудио
/// Play2D молча вернёт null — звук деградирует, не блокирует UI.
/// </summary>
public sealed class UISoundPlayer
{
    private const string HoverEventName = "ui/hover";
    private const string ClickEventName = "ui/click";
    private const string ToggleOnEventName = "ui/toggle_on";
    private const string ToggleOffEventName = "ui/toggle_off";
    private const string DropdownEventName = "ui/dropdown";
    private const string TypeEventName = "ui/type";
    private const string CelebrateEventName = "ui/celebrate";

    // Быстрая проводка курсора по списку кнопок не должна превращаться в
    // очередь щелчков: один и тот же hover не чаще, чем раз в 50 мс.
    private const double HoverCooldownSeconds = 0.05;

    private readonly IAudioSystem _audio;
    private double _lastHoverTime;

    public UISoundPlayer(IAudioSystem audio)
    {
        _audio = audio;
    }

    public void PlayHover()
    {
        double now = Time.unscaledTimeAsDouble;
        if (now - _lastHoverTime < HoverCooldownSeconds)
        {
            return;
        }

        _lastHoverTime = now;
        Play(HoverEventName);
    }

    public void PlayClick() => Play(ClickEventName);

    /// <param name="turningOn">Куда переключается тумблер: true — включается.</param>
    public void PlayToggle(bool turningOn) => Play(turningOn ? ToggleOnEventName : ToggleOffEventName);

    /// <summary>Раскрытие выпадающего списка (свип поверх клика по полю).</summary>
    public void PlayDropdown() => Play(DropdownEventName);

    /// <summary>Нажатие клавиши в режиме перехвата привязки («нажмите клавишу»).</summary>
    public void PlayType() => Play(TypeEventName);

    /// <summary>Особое действие: «Играть», «Выход» — вместо обычного клика.</summary>
    public void PlayCelebrate() => Play(CelebrateEventName);

    private void Play(string eventName) => _audio.Play2D(eventName, AudioLayer.UIDefault());
}
