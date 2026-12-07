#nullable enable

using System;

using Fodinae.UI.Binding;
using Kern.AssetPipeline.Loading;
using Kern.Core.Interfaces;
using Kern.Networking;
using MinesServer.Data;
using MinesServer.Networking.Contracts.Packets;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using MinesServer.Networking.Server.Packets.GUI.Components.Input;
using MinesServer.Networking.Server.Packets.GUI.Components.Visual;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer.Unity;

namespace Kern.UI.ServerWindows;

/// <summary>
/// Разовый прогрев конвейера сборки серверных окон.
///
/// Плеер под Windows работает на Mono (JIT), и первая сборка окна за сеанс
/// компилирует весь конвейер: билдеры всех компонентов, контролы UI Toolkit
/// (ScrollView, Slider, DropdownField, TextField, Selectable), SmartFormat с
/// NCalc. Замер показывает 2,5–3 с на первом окне (репорты: маркет, пак —
/// «профриживает на пару секунд») и 0–6 мс на всех последующих, включая окна
/// на 200 элементов. Прогрев собирает маленькое дерево со всеми типами
/// компонентов и живым шаблоном биндинга в первый кадр сцены мира — пока
/// вид закрыт загрузкой, задолго до первого окна.
/// </summary>
public sealed class PacketUIWarmup : IStartable
{
    private readonly IAssetLoader _assetLoader;
    private readonly IAsyncOperationSupervisor _operations;
    private readonly IWebAssetLoader _webAssetLoader;

    public PacketUIWarmup(
        IAssetLoader assetLoader,
        IAsyncOperationSupervisor operations,
        IWebAssetLoader webAssetLoader)
    {
        _assetLoader = assetLoader;
        _operations = operations;
        _webAssetLoader = webAssetLoader;
    }

    public void Start()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Warmup();
        }
        catch (Exception exception)
        {
            // Прогрев — оптимизация входа в мир: сбой не должен остановить
            // сцену. Ошибка видна в журнале, реальное окно соберётся как раньше.
            Debug.LogException(exception);
            return;
        }

        Debug.Log($"[PacketUI] Прогрев сборки окон: {watch.ElapsedMilliseconds} мс.");
    }

    // internal: тест собирает прогрев тем же путём, что и Start.
    internal VisualElement Warmup()
    {
        DockPanelPacket tree = WarmupTree();
        PacketUIBuilder builder = new(_assetLoader, _operations, _webAssetLoader);
        VisualElement element = builder.Build(tree);
        // Биндинг и порядок кликабельных — те же шаги, что в BuildWindowContent.
        var binding = new WindowBinding();
        binding.Bind(element);
        binding.Dispose();
        ClickableElementOrder.Collect(tree);
        // Дерево в панель не попадает: раскладка и отрисовка прогреву не нужны,
        // фриз давала именно сборка.
        return element;
    }

    // Пустой URI — договорённость «картинки нет»: ImagePacketBuilder не
    // планирует загрузку, поэтому прогрев не порождает сетевых операций.
    private static ImagePacket BlankImage() =>
        new() { URI = "", Width = 16, Height = 16 };

    private static DockPanelPacket WarmupTree()
    {
        var panel = new PanelPacket
        {
            Style = new GUIStylePacket
            {
                Background = System.Drawing.Color.FromArgb(255, 32, 32, 40),
                Border = System.Drawing.Color.FromArgb(255, 80, 80, 96),
                BorderWidth = 1,
                Margin = new Margins(2, 2, 2, 2),
                Padding = new Margins(4, 4, 4, 4),
            },
            AttachedProperties = [new StringPairPacket(AttachedPropertyKeys.DockPanelDock, "Left")],
        };
        var canvas = new CanvasPacket
        {
            Children =
            [
                new TextPacket
                {
                    Text = "Канвас",
                    AttachedProperties =
                    [
                        new StringPairPacket(AttachedPropertyKeys.CanvasX, "10"),
                        new StringPairPacket(AttachedPropertyKeys.CanvasY, "10"),
                    ],
                },
            ],
        };
        var grid = new GridPacket
        {
            Columns = [0],
            Rows = [0, 0],
            Children =
            [
                new TextPacket
                {
                    Text = "Сетка",
                    AttachedProperties =
                    [
                        new StringPairPacket(AttachedPropertyKeys.GridRow, "1"),
                        new StringPairPacket(AttachedPropertyKeys.GridColumn, "0"),
                    ],
                },
            ],
        };
        var strip = new DockPanelPacket
        {
            Children =
            [
                new LinePacket
                {
                    Direction = LineDirection.Vertical,
                    AttachedProperties = [new StringPairPacket(AttachedPropertyKeys.DockPanelDock, "Left")],
                },
                new TextPacket
                {
                    Text = "Лента",
                    AttachedProperties = [new StringPairPacket(AttachedPropertyKeys.DockPanelDock, "Left")],
                },
            ],
        };
        var column = new DockPanelPacket
        {
            Children =
            [
                new LinePacket
                {
                    Direction = LineDirection.Horizontal,
                    AttachedProperties = [new StringPairPacket(AttachedPropertyKeys.DockPanelDock, "Top")],
                },
            ],
        };

        // Корень смешанных стыковок (Left у панели, остальные — Top) идёт
        // через обёртки DockPanel.Fill; strip и column покрывают однородные
        // ветки. Шаблон с {:calc} и именованное поле прогревают SmartFormat
        // и NCalc — без них первый биндинг окна платил бы за их инициализацию.
        return new DockPanelPacket
        {
            Children =
            [
                panel,
                new TextPacket
                {
                    Text = "Прогрев биндинга: {:calc:{warmup_input} * 2}",
                    AttachedProperties = [new StringPairPacket(AttachedPropertyKeys.TextFont, "Display")],
                },
                new TextPacket
                {
                    Text = "Действие",
                    OnClickContext = "warmup",
                    AttachedProperties =
                    [
                        new StringPairPacket(AttachedPropertyKeys.ButtonShape, ButtonShapeValues.Notched),
                        new StringPairPacket(AttachedPropertyKeys.DockPanelDock, "Left"),
                    ],
                },
                new ImagePacket
                {
                    AttachedProperties =
                    [
                        new StringPairPacket(AttachedPropertyKeys.ElementWidth, "24"),
                        new StringPairPacket(AttachedPropertyKeys.ElementHeight, "24"),
                    ],
                },
                canvas,
                grid,
                new ScrollViewerPacket
                {
                    Name = "warmup_scroll",
                    VerticalScrollBar = ScrollbarVisibility.Hidden,
                    HorizontalScrollBar = ScrollbarVisibility.Visible,
                    Children = [BlankImage()],
                },
                strip,
                column,
                new TextBoxPacket
                {
                    Name = "warmup_input",
                    DefaultValue = "2",
                    Placeholder = "Прогрев",
                },
                new SelectablePacket
                {
                    Name = "warmup_selectable",
                    Checked = BlankImage(),
                    Unchecked = BlankImage(),
                },
                new SliderPacket
                {
                    Name = "warmup_slider",
                    MinValue = 0,
                    MaxValue = 100,
                    Knob = new ImagePacket { URI = "", Width = 12, Height = 12 },
                },
                new IntDropdownPacket
                {
                    Name = "warmup_int_dropdown",
                    Values = [0, 1],
                },
                new StringDropdownPacket
                {
                    Name = "warmup_string_dropdown",
                    Values = ["a", "b"],
                    DefaultValue = "a",
                },
            ],
        };
    }
}
