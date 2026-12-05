#nullable enable

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Input;

// Чистый сервис контейнера: ни рендера, ни transform (docs/architecture/SCENE_STANDARD.md §1).
public sealed class UIInputManager
{
    private readonly List<VisualElement> _modalStack = new();
    private int _escapeConsumedFrame = -1;

    public bool IsChatFocused { get; set; }

    public bool IsPauseMenuOpen { get; set; }

    public bool IsProgrammatorOpen { get; set; }

    // Игрок печатает в текстовом поле HUD вне чата (имя метки на карте). Как фокус
    // чата: пока поле в фокусе, игровые клавиши молчат — буквы идут в имя, а не
    // в робота, карту и чат.
    public bool IsTextInputFocused { get; set; }

    // Идёт перехват новой клавиши на вкладке «Управление»: игровые хоткеи
    // (IPlayerInput) и Escape меню паузы на это время молчат, нажатие —
    // это выбор бинда, а не действие.
    public bool IsKeyCaptureInProgress { get; set; }

    public bool IsModalOpen
    {
        get
        {
            PruneDetachedModals();
            return _modalStack.Count > 0;
        }
    }

    public bool IsInputBlocked =>
        IsModalOpen || IsChatFocused || IsTextInputFocused || IsPauseMenuOpen || IsProgrammatorOpen;

    // Escape за кадр обрабатывает ровно один владелец. Порядок Update между
    // чатом и меню паузы не задан: без этого одно нажатие закрывало чат и тут
    // же открывало меню.
    public bool IsEscapeConsumedThisFrame => _escapeConsumedFrame == Time.frameCount;

    public void ConsumeEscape()
    {
        _escapeConsumedFrame = Time.frameCount;
    }

    // Колесо в этом кадре отдано прокрутке UI (лог глобального чата). Ставится
    // обработчиком WheelEvent на окне чата и живёт ровно кадр: зум камеры
    // на жест молчит. События UI Toolkit разбираются до Update скриптов,
    // поэтому флаг уже актуален, когда CameraFollow читает колесо.
    public int WheelClaimedByUIFrame { get; private set; } = -1;

    public bool IsWheelClaimedByUI => WheelClaimedByUIFrame == Time.frameCount;

    public void NotifyWheelClaimedByUI() => WheelClaimedByUIFrame = Time.frameCount;

    public void PushModal(VisualElement modalElement)
    {
        if (modalElement != null && !_modalStack.Contains(modalElement))
        {
            _modalStack.Add(modalElement);
        }
    }

    public void PopModal(VisualElement modalElement)
    {
        if (modalElement != null)
        {
            _modalStack.Remove(modalElement);
        }

        PruneDetachedModals();
    }

    private void PruneDetachedModals()
    {
        for (int i = _modalStack.Count - 1; i >= 0; i--)
        {
            VisualElement element = _modalStack[i];
            if (element == null || element.panel == null)
            {
                _modalStack.RemoveAt(i);
            }
        }
    }
}
