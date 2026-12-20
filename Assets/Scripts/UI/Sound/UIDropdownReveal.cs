#nullable enable

using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Sound;

/// <summary>
/// Выдвижение попапа выпадающего списка. Контейнер GenericDropdownMenu
/// (unity-base-dropdown) появляется в панели сразу в полном виде — своей
/// анимации у него нет, поэтому добавляем «выдвижение из-под поля»: рост
/// scale-Y от 0.75 при origin сверху, сдвиг −10px и быстрый набор непрозрачности
/// (полная к середине), ease-out cubic, 150 мс. Меню открывается после
/// отпускания кнопки поля, поэтому поиск контейнера ретраится несколько
/// кадров, пока элемент не появится в дереве, и прекращается по таймауту.
/// </summary>
public static class UIDropdownReveal
{
    private const string MenuContainerClass = "unity-base-dropdown__container-outer";
    private const string MenuRootClass = "unity-base-dropdown";

    // Немного длиннее --dur: движение выдвижения должно быть заметно глазу.
    private const float DurationSeconds = 0.15f;
    private const float StartOffsetPixels = -10f;
    private const float StartScaleY = 0.75f;
    private const long PollIntervalMs = 16;
    private const double MaxWaitSeconds = 0.3;

    public static void Play(VisualElement root)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + MaxWaitSeconds;
        IVisualElementScheduledItem? poll = null;
        poll = root.schedule.Execute(() =>
        {
            VisualElement? menu = root.Q(className: MenuContainerClass) ?? root.Q(className: MenuRootClass);
            if (menu != null)
            {
                poll!.Pause();
                Reveal(menu);
                return;
            }

            if (Time.realtimeSinceStartupAsDouble > deadline)
            {
                poll!.Pause();
            }
        }).Every(PollIntervalMs);
    }

    private static void Reveal(VisualElement menu)
    {
        double start = Time.realtimeSinceStartupAsDouble;
        menu.style.transformOrigin = new TransformOrigin(Length.Percent(50f), Length.Percent(0f));
        menu.style.opacity = 0f;
        menu.style.translate = new Translate(0f, StartOffsetPixels);
        menu.style.scale = new Scale(new Vector2(1f, StartScaleY));

        IVisualElementScheduledItem? tween = null;
        tween = menu.schedule.Execute(() =>
        {
            float progress = (float)((Time.realtimeSinceStartupAsDouble - start) / DurationSeconds);
            if (progress >= 1f)
            {
                menu.style.opacity = 1f;
                menu.style.translate = new Translate(0f, 0f);
                menu.style.scale = new Scale(Vector2.one);
                tween!.Pause();
                return;
            }

            float eased = 1f - (1f - progress) * (1f - progress) * (1f - progress); // ease-out cubic
            // Непрозрачность набирается к середине движения: читается не как
            // fade-in, а как выдвижение уже видимого списка.
            menu.style.opacity = Mathf.Clamp01(eased * 2f);
            menu.style.translate = new Translate(0f, StartOffsetPixels * (1f - eased));
            menu.style.scale = new Scale(new Vector2(1f, StartScaleY + (1f - StartScaleY) * eased));
        }).Every(PollIntervalMs);
    }
}
