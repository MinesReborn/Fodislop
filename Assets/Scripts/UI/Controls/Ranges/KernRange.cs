#nullable enable

using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Controls;

// Ползунок макета (micro.css :is(.pk-slider, .range input)): бегунок буквой «Т» — планка 3 px и ножка 2 px,
// под дорожкой риски по четвертям (0, 25, 50, 75, 100 %). Стандартный Slider этих частей не имеет —
// они добавляются в его дорожку и бегунок; вид — Kern.uss (.range__tick, .range__thumb-*).
public static class KernRange
{
    public static void Decorate(Slider slider)
    {
        VisualElement? dragContainer = slider.Q(className: "unity-base-slider__drag-container");
        VisualElement? dragger = slider.Q(className: "unity-base-slider__dragger");
        if (dragContainer == null || dragger == null || dragger.Q(className: "range__thumb-bar") != null)
        {
            return;
        }

        var bar = new VisualElement { pickingMode = PickingMode.Ignore };
        bar.AddToClassList("range__thumb-bar");
        var stem = new VisualElement { pickingMode = PickingMode.Ignore };
        stem.AddToClassList("range__thumb-stem");
        dragger.Add(bar);
        dragger.Add(stem);

        // Своя заливка: движок перезаписывает ширину встроенной заливки после
        // нашего синка — рисуем свою. Слой — НАД треком (под ним трек закроет
        // заливку собой), ПОД бегунком
        var fill = new VisualElement { pickingMode = PickingMode.Ignore };
        fill.AddToClassList("range__fill");
        var tracker = dragContainer.Q(className: "unity-base-slider__tracker");
        dragContainer.Insert(tracker != null ? dragContainer.IndexOf(tracker) + 1 : 0, fill);

        var ticks = new VisualElement { pickingMode = PickingMode.Ignore };
        ticks.AddToClassList("range__ticks");
        for (int i = 0; i <= 4; i++)
        {
            var tick = new VisualElement { pickingMode = PickingMode.Ignore };
            tick.AddToClassList("range__tick");
            // Последняя риска — у правого края изнутри, а не за ним
            if (i == 4)
            {
                tick.style.right = 0;
            }
            else
            {
                tick.style.left = Length.Percent(i * 25f);
            }

            ticks.Add(tick);
        }

        dragContainer.Insert(0, ticks);

        // Заливка = центр бегунка в его фактическом положении (читаем из
        // layout'а бегунка — движок может позиционировать его как угодно):
        // ширину задаёт код, движок её не перезаписывает (встроенная заливка
        // скрыта в Kern.uss)
        void SyncFill()
        {
            if (fill == null || dragger == null || dragContainer == null)
            {
                return;
            }

            Rect draggerWorld = dragger.worldBound;
            Rect containerWorld = dragContainer.worldBound;
            if (draggerWorld.width <= 0f || containerWorld.width <= 0f)
            {
                return;
            }

            float centerInContainer = draggerWorld.center.x - containerWorld.xMin;
            fill.style.width = Mathf.Clamp(centerInContainer, 0f, containerWorld.width);
        }

        slider.RegisterValueChangedCallback(_ => SyncFill());
        dragger.RegisterCallback<GeometryChangedEvent>(_ => SyncFill());
        SyncFill();
    }
}
