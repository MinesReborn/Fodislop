#nullable enable

using UnityEngine.UIElements;

namespace Kern.UI.Windows;

// Оверлей диалога (сообщение сервера, вопрос про ссылку) — последний ребёнок корня панели,
// поверх серверных окон. Сервер шлёт MessageBox до перерисовки окна (CloseWindow + OpenWindow
// идут после команды клика), и новый рендер окна, добавленный в корень позже, оказывался
// поверх диалога — вместе с ним закрывалась и кнопка «Понятно».
internal static class DialogLayer
{
    /// <summary>Ставит оверлей последним ребёнком его родителя; оверлей без родителя или уже
    /// последний на месте не трогает.</summary>
    public static void Raise(VisualElement overlay)
    {
        VisualElement? parent = overlay.parent;
        if (parent == null || parent.childCount == 0 || parent[parent.childCount - 1] == overlay)
        {
            return;
        }

        // Перестановка внутри списка детей, без отцепления от панели: RemoveFromHierarchy
        // и Add сняли бы оверлей с панели и остановили бы его планировщик клавиш.
        overlay.PlaceInFront(parent[parent.childCount - 1]);
    }
}
