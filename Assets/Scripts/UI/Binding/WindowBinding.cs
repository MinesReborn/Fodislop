using SmartFormat;
using SmartFormat.Extensions;
using System;
using System.Collections.Generic;
using Kern.UI.Controls;
using UnityEngine.UIElements;

namespace Fodinae.UI.Binding
{
    /// <summary>
    /// Manages SmartFormat binding for a single GUI window.
    /// Scans the VisualElement tree for named input controls (value sources)
    /// and text elements containing templates (value consumers).
    /// When any input changes, all templates are re-evaluated.
    /// </summary>
    public class WindowBinding : IDisposable
    {
        // Один форматтер на домен: биндинг работает только в главном потоке, а
        // SmartFormatter не хранит состояния между вызовами Format. Персборка
        // стопки расширений на каждое окно — лишняя работа на тёплом пути.
        private static readonly SmartFormatter SharedFormatter = CreateFormatter();

        private static bool _prewarmed;

        private readonly SmartFormatter _formatter;
        private readonly Dictionary<string, VisualElement> _inputs = new();
        private readonly Dictionary<TextElement, string> _templates = new();
        private readonly List<Action> _unsubscribers = new();
        private bool _disposed;

        public WindowBinding()
        {
            _formatter = SharedFormatter;
        }

        private static SmartFormatter CreateFormatter()
        {
            var formatter = new SmartFormatter();
            formatter.AddExtensions(
                new DefaultSource(),
                new DictionarySource()
            );
            formatter.AddExtensions(
                new DefaultFormatter(),
                new LogiCalcFormatter()
            );
            return formatter;
        }

        /// <summary>
        /// Прогревает стопку SmartFormat+NCalc до первого окна с {:calc}-шаблонами.
        /// Первое вычисление JIT-ит несколько сборок (SmartFormat, NCalc, Parlot,
        /// Genumerics, BigDecimal) — без прогрева это 3–4 секунды на главном потоке
        /// внутри сборки окна (фриз бокса и маркета при первом открытии).
        /// Вызывается при построении презентера окон — под экраном загрузки сцены.
        /// </summary>
        public static void Prewarm()
        {
            if (_prewarmed)
            {
                return;
            }

            _prewarmed = true;
            try
            {
                // Шаблон повторяет форму серверных Template(): {name}-плейсхолдеры
                // SmartFormat, которые calc-форматтер конвертирует в параметры NCalc.
                var values = new Dictionary<string, object> { ["prewarm_a"] = 1, ["prewarm_b"] = 2 };
                _ = SharedFormatter.Format("{:calc(N0):({prewarm_a} + {prewarm_b} * 2)}", values);
            }
            catch (Exception exception)
            {
                // Прогрев не имеет права ронять сцену: без него окна просто
                // отыгрывают холодный старт на первом {:calc}-шаблоне, как раньше.
                UnityEngine.Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Bind to a fully-built window VisualElement tree.
        /// Discovers inputs and templates, then performs the initial format pass.
        /// </summary>
        public void Bind(VisualElement root)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WindowBinding));

            ClearBindings();
            CollectInputs(root);
            CollectTemplates(root);
            RefreshAll();
        }

        private void CollectInputs(VisualElement element)
        {
            // Named input controls become binding sources.
            if (!string.IsNullOrEmpty(element.name) && IsInputElement(element))
            {
                _inputs[element.name] = element;
                RegisterValueChangeHandler(element);
            }

            foreach (var child in element.Children())
            {
                CollectInputs(child);
            }
        }

        private void CollectTemplates(VisualElement element)
        {
            // TextElement covers labels and clickable text buttons. The protocol
            // has no dedicated Button component; clickable text is still text.
            if (element is TextElement text && IsTemplate(text.text))
            {
                _templates[text] = text.text;
            }

            foreach (var child in element.Children())
            {
                CollectTemplates(child);
            }
        }

        private static bool IsInputElement(VisualElement element)
        {
            if (element is TextField) return true;
            if (element is DropdownField) return true;
            if (element is Slider) return true;
            if (element is Toggle) return true;
            if (element is Selectable) return true;
            return false;
        }

        // Treat braces as a template only when they actually reference a named
        // input or use the formatter syntax. Arbitrary braces in server text
        // stay literal instead of being handed to SmartFormat on every refresh.
        private bool IsTemplate(string text)
        {
            if (string.IsNullOrEmpty(text) ||
                !text.Contains('{') ||
                !text.Contains('}'))
            {
                return false;
            }

            if (text.Contains("{:calc", StringComparison.Ordinal))
            {
                return true;
            }

            foreach (string name in _inputs.Keys)
            {
                string token = "{" + name;
                int start = text.IndexOf(token, StringComparison.Ordinal);
                while (start >= 0)
                {
                    int end = start + token.Length;
                    if (end < text.Length)
                    {
                        char next = text[end];
                        if (next == '}' || next == ':' || char.IsWhiteSpace(next))
                        {
                            return true;
                        }
                    }

                    start = text.IndexOf(token, start + 1, StringComparison.Ordinal);
                }
            }

            return false;
        }

        private void RegisterValueChangeHandler(VisualElement element)
        {
            switch (element)
            {
                case TextField textField:
                    EventCallback<ChangeEvent<string>> textHandler = _ => RefreshAll();
                    textField.RegisterValueChangedCallback(textHandler);
                    _unsubscribers.Add(() => textField.UnregisterValueChangedCallback(textHandler));
                    break;
                case DropdownField dropdown:
                    EventCallback<ChangeEvent<string>> dropdownHandler = _ => RefreshAll();
                    dropdown.RegisterValueChangedCallback(dropdownHandler);
                    _unsubscribers.Add(() => dropdown.UnregisterValueChangedCallback(dropdownHandler));
                    break;
                case Slider slider:
                    EventCallback<ChangeEvent<float>> sliderHandler = _ => RefreshAll();
                    slider.RegisterValueChangedCallback(sliderHandler);
                    _unsubscribers.Add(() => slider.UnregisterValueChangedCallback(sliderHandler));
                    break;
                case Toggle toggle:
                    EventCallback<ChangeEvent<bool>> toggleHandler = _ => RefreshAll();
                    toggle.RegisterValueChangedCallback(toggleHandler);
                    _unsubscribers.Add(() => toggle.UnregisterValueChangedCallback(toggleHandler));
                    break;
                case Selectable selectable:
                    EventCallback<ChangeEvent<bool>> selectableHandler = _ => RefreshAll();
                    selectable.RegisterValueChangedCallback(selectableHandler);
                    _unsubscribers.Add(() => selectable.UnregisterValueChangedCallback(selectableHandler));
                    break;
            }
        }

        private void RefreshAll()
        {
            if (_disposed) return;

            // Collect current values from all input controls by name
            var values = new Dictionary<string, object>(_inputs.Count);
            foreach (var kvp in _inputs)
            {
                values[kvp.Key] = GetControlValue(kvp.Value);
            }

            // Re-evaluate all text templates
            foreach (var kvp in _templates)
            {
                try
                {
                    kvp.Key.text = _formatter.Format(kvp.Value, values);
                }
                catch
                {
                    // Leave the template text as-is if formatting fails
                }
            }
        }

        private static object GetControlValue(VisualElement element)
        {
            return element switch
            {
                TextField tf => tf.value,
                DropdownField dd => dd.value,
                Slider sl => sl.value,
                Toggle tg => tg.value,
                Selectable sel => sel.value,
                _ => null
            };
        }

        private void ClearBindings()
        {
            foreach (Action unsubscribe in _unsubscribers)
            {
                unsubscribe();
            }

            _unsubscribers.Clear();
            _inputs.Clear();
            _templates.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ClearBindings();
        }
    }
}
