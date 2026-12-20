#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using Kern.Networking;
using MinesServer.Data;
using MinesServer.Networking.Client.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using MinesServer.Networking.Server.Packets.GUI.Components.Input;
using MinesServer.Networking.Server.Packets.GUI.Components.Visual;
using MinesServer.Networking.Contracts.Packets;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer.Unity;

using Kern.AssetPipeline.Loading;
using Fodinae.UI.Binding;
using Kern.Networking.Gateways;
using Kern.UI.Input;
using Kern.UI.Windows;

namespace Kern.UI.ServerWindows;

public sealed class ServerWindowPresenter : IDisposable
{
    private readonly IAssetLoader _assetLoader;
    private readonly IAsyncOperationSupervisor _operations;
    private readonly IWebAssetLoader _webAssetLoader;
    private readonly UIInputManager _uiInputManager;
    private readonly INetworkService _networkService;
    private readonly UIDocument _document;
    private readonly WindowCommandStream _commands;
    private readonly ModalWindowHandler _modalWindowHandler;
    private readonly LinkDialogHandler _linkDialog;
    private readonly IWorldPresentationState? _presentationState;
    private readonly List<ServerWindowState> _openWindows = [];
    private readonly Queue<Action> _pendingWindowCommands = new();
    private bool _isFlushingWindowCommands;

    // Прокрутка по тегу раскладки. OpenWindow с новым тегом — это другая
    // раскладка (вкладка/переход), и её прежняя прокрутка должна пережить
    // возврат. CloseWindow закрывает окно целиком, поэтому очищает весь store.
    private readonly Dictionary<string, WindowScrollMemory> _scrollByTag = new(StringComparer.Ordinal);

    public ServerWindowPresenter(
        ILocalizationService localization,
        IAssetLoader assetLoader,
        UIInputManager uiInputManager,
        INetworkService networkService,
        UIDocument document,
        WindowCommandStream commands,
        IAsyncOperationSupervisor operations,
        IWebAssetLoader webAssetLoader,
        IWorldPresentationState? presentationState = null)
    {
        _assetLoader = assetLoader;
        _operations = operations;
        _webAssetLoader = webAssetLoader;
        _uiInputManager = uiInputManager;
        _networkService = networkService;
        _document = document;
        _commands = commands;
        _presentationState = presentationState;
        _modalWindowHandler = new ModalWindowHandler(document, uiInputManager, assetLoader, webAssetLoader, operations);
        // Прогрев биндинг-стопки (SmartFormat+NCalc) — под экраном загрузки сцены,
        // иначе первое окно с {:calc}-шаблонами (бокс, маркет) фризило на 3–4 с.
        WindowBinding.Prewarm();
        _commands.OpenRequested += Open;
        _commands.CloseRequested += Close;
        _commands.ModalRequested += ShowModal;
        _linkDialog = new LinkDialogHandler(document, uiInputManager, localization);
        _commands.LinkRequested += ShowLink;
        if (_presentationState != null)
        {
            _presentationState.Changed += OnPresentationStateChanged;
        }
    }

    public bool HasOpenWindows => _openWindows.Count > 0;

    public string? TopWindowTag => _openWindows.Count > 0 ? _openWindows[^1].Tag : null;

    private void CaptureScroll(ServerWindowState state)
    {
        if (string.IsNullOrEmpty(state.Tag))
        {
            return;
        }

        _scrollByTag[state.Tag] = WindowScrollMemory.Capture(state.Tag, state.Frame);
    }

    private void RestoreScroll(string tag, VisualElement frame)
    {
        if (string.IsNullOrEmpty(tag) ||
            !_scrollByTag.TryGetValue(tag, out WindowScrollMemory? memory))
        {
            return;
        }

        memory.Restore(tag, frame);
    }

    public bool IsModalShowing => _modalWindowHandler.IsShowing || _linkDialog.IsShowing;

    /// <summary>
    /// ESC отправляет обычный ElementClickPacket по элементу, явно помеченному
    /// как действие закрытия. Если доступного действия нет, возвращает false,
    /// чтобы ESC не превращался в клик по случайному элементу.
    /// </summary>
    public bool TryRequestCloseTopWindow()
    {
        if (_openWindows.Count == 0)
        {
            return false;
        }

        ServerWindowState state = _openWindows[^1];
        for (int index = 0; index < state.ClickableOrder.Count; index++)
        {
            IGUIComponentPacket packet = state.ClickableOrder[index];
            if (!TextPacketBuilder.IsCloseAction(packet))
            {
                continue;
            }

            VisualElement? element = FindPacketElement(state.Frame, packet);
            if (element == null || !IsActionAvailable(element))
            {
                continue;
            }

            InvokeServerAction(state, index);
            return true;
        }

        // A window may have no close action, or only a disabled/hidden one.
        // In that case ESC must stay available to the rest of the UI.
        return false;
    }

    private static bool IsActionAvailable(VisualElement element)
    {
        if (element.panel == null || !element.enabledInHierarchy || !element.visible)
        {
            return false;
        }

        for (VisualElement? current = element; current != null; current = current.parent)
        {
            if (!current.visible || current.resolvedStyle.display == DisplayStyle.None)
            {
                return false;
            }
        }

        return element.pickingMode != PickingMode.Ignore;
    }

    /// <summary>
    /// Закрыть серверное окно. Вызывается из PauseMenu: он владеет Escape в
    /// фазе Update, и модалка должна гаситься там же — иначе нажатие
    /// открывало паузу поверх заблокированного ввода, а окно оставалось.
    /// </summary>
    public void DismissModal()
    {
        _modalWindowHandler.Hide();
        _linkDialog.Hide();
    }

    public void Dispose()
    {
        _commands.OpenRequested -= Open;
        _commands.CloseRequested -= Close;
        _commands.ModalRequested -= ShowModal;
        _commands.LinkRequested -= ShowLink;
        if (_presentationState != null)
        {
            _presentationState.Changed -= OnPresentationStateChanged;
        }
        _pendingWindowCommands.Clear();

        // Оверлей тоже убирается. Панель документа переживает сцену, и оставшийся
        // элемент копился между входами в игру: новый обработчик создавал второй,
        // а поиск по классу отдавал старый, скрытый. Плюс Dispose снимает
        // подписку на планировщик.
        _modalWindowHandler.Dispose();
        _linkDialog.Dispose();
        foreach (ServerWindowState state in _openWindows)
        {
            state.Overlay.RemoveFromHierarchy();
        }

        _openWindows.Clear();
        _scrollByTag.Clear();
        _commands.SetServerWindowVisibility(false);
    }

    private void Open(OpenWindowPacket packet)
    {
        if (ShouldHoldWindowUpdates())
        {
            _pendingWindowCommands.Enqueue(() => Open(packet));
            return;
        }

        try
        {
            OpenCore(packet);
        }
        catch (Exception exception)
        {
            Debug.LogError($"[PacketUI] Failed to open window '{packet.WindowTag}' " +
                $"({packet.Width}x{packet.Height}): {exception}");
            throw;
        }
    }

    private void OpenCore(OpenWindowPacket packet)
    {
        if (packet.Content == null || packet.Width == 0 || packet.Height == 0)
        {
            throw new InvalidOperationException(
                $"[PacketUI] Invalid OpenWindowPacket tag='{packet.WindowTag}', " +
                $"size={packet.Width}x{packet.Height}, " +
                $"root={packet.Content?.GetType().Name ?? "null"}: " +
                "missing content or zero window dimensions.");
        }

        // UIDocument може бути вимкненим (BypassGameUI). Серверне вікно потребує
        // активного дерева — вмикаємо документ перед додаванням елемента.
        if (!_document.enabled)
        {
            _document.enabled = true;
        }

        VisualElement element = new();
        element.AddToClassList("packet-window-overlay");
        VisualElement frame = new();
        frame.AddToClassList("packet-window-frame");
        frame.style.width = packet.Width;

        frame.style.height = packet.Height;

        // Тема окна выбирается сервером: Kern — скин главной темы, SciFi —
        // скин игровых окон. Подложка с точками и векторным зоном — фон
        // экрана авторизации: она уместна только в сцене меню (презентер без
        // состояния мира). В игре красится только корпус панели на рамке —
        // иначе оверлей весь сеанс затемнял бы мир и накрывал его точками.
        if (packet.Theme == WindowTheme.Kern)
        {
            frame.AddToClassList("packet-window--kern");
            if (_presentationState is null)
            {
                element.AddToClassList("packet-window-overlay--kern");
                Screens.KernVector.Attach(element);
            }
            else
            {
                Screens.KernVector.Attach(frame);
            }
        }

        element.Add(frame);
        var state = new ServerWindowState
        {
            Tag = packet.WindowTag,
            Overlay = element,
            Frame = frame,
            Tree = packet.Content,
        };

        // Временный замер этапов (репорт: маркет сильно лагает при заходе).
        // Лог показывает, какой именно этап съедает время: сборка дерева,
        // регистрация кликабельных.
        var openWatch = System.Diagnostics.Stopwatch.StartNew();
        BuildWindowContent(state);
        // Клик по телу окна вне текстового поля снимает фокус только с
        // текстового поля. Сам frame не становится фокусной целью: иначе
        // клик по пустому месту перетягивал бы фокус с кнопок и слайдеров.
        frame.RegisterCallback<PointerDownEvent>(e =>
        {
            for (VisualElement? target = e.target as VisualElement; target != null; target = target.parent)
            {
                if (target is TextField)
                {
                    return;
                }
            }

            if (frame.focusController.focusedElement is TextField focusedField)
            {
                focusedField.Blur();
            }
        });
        long buildMs = openWatch.ElapsedMilliseconds;
        int elementCount = 0;
        CountTree(element);
        void CountTree(VisualElement e)
        {
            elementCount++;
            foreach (VisualElement child in e.Children())
            {
                CountTree(child);
            }
        }

        // Легаси-GUI — одно окно на игрока: новое содержимое (действие, вкладка,
        // переход) приходит отдельным OpenWindow, а тег описывает раскладку.
        // Поэтому новый OpenWindow закрывает ВСЕ прежние окна, а не пытается
        // заменить одно по тегу. Без этого копии окон накапливаются в иерархии
        // весь сеанс: каждая остаётся в layout и модальном стеке под новой, и
        // лаги растут с каждым кликом (репорт: маркет сильно лагает при заходе).
        foreach (ServerWindowState old in _openWindows)
        {
            // OpenWindow с новым тегом — другая раскладка (вкладка/переход),
            // а не закрытие окна: сохраняем прокрутку под её тегом.
            CaptureScroll(old);
            old.Binding?.Dispose();
            _uiInputManager.PopModal(old.Overlay);
            old.Overlay.RemoveFromHierarchy();
        }

        _openWindows.Clear();
        // До первой раскладки: новый рендер открывается уже прокрученным, без
        // кадра с началом списка. Прокрутка других раскладок остаётся в store
        // до закрытия окна.
        RestoreScroll(packet.WindowTag, state.Frame);
        _document.rootVisualElement.Add(element);
        RaiseDialogs();
        _uiInputManager.PushModal(element);
        // Рендер добавляет оверлей последним ребёнком корня и перекрывает
        // открытые диалоги; они обязаны остаться над окном при любом порядке
        // пакетов — OpenURLPacket может прийти до перерисовки.
        if (_linkDialog.IsShowing)
        {
            _linkDialog.RaiseToTop();
        }

        if (_modalWindowHandler.IsShowing)
        {
            _modalWindowHandler.RaiseToTop();
        }

        _openWindows.Add(state);
        _commands.SetServerWindowVisibility(true);
        Debug.Log($"[PacketUI] Открыто окно '{packet.WindowTag}' ({packet.Width}x{packet.Height}): " +
            $"элементов {elementCount}; сборка {buildMs} мс.");
        Kern.Diagnostics.Frames.FrameEventLog.Record(
            $"ServerWindow.Open '{packet.WindowTag}' сборка {buildMs} мс, элементов {elementCount}");
        LogImageUris(packet);
    }

    // Сервер шлёт сообщение в обработчике клика, а окно перерисовывает следом: без этого
    // новый рендер окна вставал поверх сообщения и закрывал его кнопку.
    private void RaiseDialogs()
    {
        if (_modalWindowHandler.IsShowing)
        {
            _modalWindowHandler.BringToFront();
        }

        if (_linkDialog.IsShowing)
        {
            _linkDialog.BringToFront();
        }
    }

    // Имена картинок, которые сервер дал окну, остаются в логе: по ним видно, что клиент берёт из своих
    // файлов, а что должен получить от сервера (скины окна респауна, иконки строений).
    private static void LogImageUris(OpenWindowPacket packet)
    {
        List<string> uris = new();
        CollectImageUris(packet.Content, uris);
        if (uris.Count == 0)
        {
            return;
        }

        Debug.Log($"[PacketUI] Картинки окна '{packet.WindowTag}': {string.Join(", ", uris)}.");
    }

    private static void CollectImageUris(IGUIComponentPacket packet, List<string> uris)
    {
        switch (packet)
        {
            case ImagePacket image:
                AddImageUri(image, uris);
                break;
            case SelectablePacket selectable:
                AddImageUri(selectable.Checked, uris);
                AddImageUri(selectable.Unchecked, uris);
                break;
            case SliderPacket slider:
                AddImageUri(slider.Knob, uris);
                break;
            default:
                break;
        }

        if (packet is IContainerComponentPacket container)
        {
            foreach (IGUIComponentPacket child in container.Children)
            {
                CollectImageUris(child, uris);
            }
        }
    }

    private static void AddImageUri(ImagePacket image, List<string> uris)
    {
        if (!string.IsNullOrEmpty(image.URI) && !uris.Contains(image.URI))
        {
            uris.Add(image.URI);
        }
    }

    /// <summary>
    /// Контент окна: сборка дерева из пакета,
    /// регистрация кликабельных, крестик. Окно строится с нуля из дерева
    /// пакета, так что индексы кликабельных и обработчики остаются
    /// согласованными между собой.
    /// </summary>
    private void BuildWindowContent(ServerWindowState state)
    {
        state.Binding?.Dispose();
        state.Binding = null;
        state.Frame.Clear();
        VisualElement packetRoot = new PacketUIBuilder(_assetLoader, _operations, _webAssetLoader).Build(state.Tree);
        packetRoot.AddToClassList("packet-window-content");
        state.Frame.Add(packetRoot);
        // Живые числа окна: именованные инпуты (слайдеры, поля) — источники,
        // текстовые элементы с {плейсхолдерами}/{:calc(...)} — потребители.
        // Без биндинга шаблоны остаются в тексте буквально.
        state.Binding = new WindowBinding();
        state.Binding.Bind(packetRoot);
        state.ClickableOrder = ClickableElementOrder.Collect(state.Tree);
        IReadOnlyDictionary<IGUIComponentPacket, int> clickableIndices =
            ClickableElementOrder.Index(state.ClickableOrder);
        RegisterClickableElements(packetRoot, packetRoot, state, clickableIndices);
    }

    private void Close(CloseWindowPacket packet)
    {
        if (ShouldHoldWindowUpdates())
        {
            _pendingWindowCommands.Enqueue(() => Close(packet));
            return;
        }

        if (_openWindows.Count == 0)
        {
            return;
        }

        ServerWindowState state = _openWindows[^1];
        // CloseWindow закрывает окно целиком; все раскладки этого окна
        // теряют сохранённую прокрутку вместе с ним.
        _scrollByTag.Clear();
        state.Binding?.Dispose();
        _uiInputManager.PopModal(state.Overlay);
        state.Overlay.RemoveFromHierarchy();
        _openWindows.RemoveAt(_openWindows.Count - 1);
        _commands.SetServerWindowVisibility(HasOpenWindows);
        Kern.Diagnostics.Frames.FrameEventLog.Record($"ServerWindow.Close '{state.Tag}'");
    }

    private void ShowLink(string url)
    {
        if (ShouldHoldWindowUpdates())
        {
            _pendingWindowCommands.Enqueue(() => ShowLink(url));
            return;
        }

        _linkDialog.Show(url);
    }

    private void ShowModal(ModalWindowPacket packet)
    {
        if (ShouldHoldWindowUpdates())
        {
            _pendingWindowCommands.Enqueue(() => ShowModal(packet));
            return;
        }

        _modalWindowHandler.Show(packet);
    }

    private void RegisterClickableElements(
        VisualElement element,
        VisualElement windowRoot,
        ServerWindowState state,
        IReadOnlyDictionary<IGUIComponentPacket, int> clickableIndices)
    {
        // Composite inputs (Selectable.Checked/Unchecked, Slider.Knob) build
        // visual-only ImagePackets. They are not children in the packet tree,
        // so they must not become independent click actions even if the server
        // put OnClickContext on them: the composite control owns the pointer.
        if (element.userData is IGUIComponentPacket componentPacket &&
            !string.IsNullOrEmpty(componentPacket.OnClickContext) &&
            clickableIndices.TryGetValue(componentPacket, out int elementIndex))
        {
            element.RegisterCallback<ClickEvent>(click =>
            {
                click.StopPropagation();
                HandleElementClick(element, windowRoot, elementIndex, state);
            });
        }

        foreach (VisualElement child in element.Children())
        {
            RegisterClickableElements(child, windowRoot, state, clickableIndices);
        }
    }

    private void InvokeServerAction(ServerWindowState state, int elementIndex)
    {
        IGUIComponentPacket packet = state.ClickableOrder[elementIndex];
        VisualElement? element = FindPacketElement(state.Frame, packet);
        VisualElement? root = FindPacketElement(state.Frame, state.Tree);
        if (element == null || root == null)
        {
            throw new InvalidOperationException($"[PacketUI] Missing action {elementIndex} in window '{state.Tag}'.");
        }

        HandleElementClick(element, root, elementIndex, state);
    }

    private static VisualElement? FindPacketElement(VisualElement element, IGUIComponentPacket packet)
    {
        if (ReferenceEquals(element.userData, packet))
        {
            return element;
        }

        foreach (VisualElement child in element.Children())
        {
            VisualElement? found = FindPacketElement(child, packet);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private void HandleElementClick(
        VisualElement clickedElement,
        VisualElement windowRoot,
        int elementIndex,
        ServerWindowState state)
    {
        if (clickedElement.userData is not IGUIComponentPacket componentPacket)
        {
            string message = $"[PacketUI] Clicked element {elementIndex} in window '{state.Tag}' " +
                "has no GUI component packet.";
            Debug.LogError(message);
            throw new InvalidOperationException(message);
        }

        // OnClickContext — указатель на контейнер входов («.» / «/n» от корня
        // окна): значения инпутов (слайдеры crys0..crys5, поле "input") собираются
        // с него и отправляются в Context — сервер подставляет их в макросы
        // %M%/%I% action-строки (ProtocolWindow.SubstituteActionMacros) до
        // диспетчеризации. Без значений кнопки типа «Продать:%M%» умирают
        // в long.Parse("%M%") на сервере.
        VisualElement? inputRoot = ClickContextResolver.ResolveRoot(
            clickedElement,
            windowRoot,
            componentPacket.OnClickContext);
        if (inputRoot == null)
        {
            string message = $"[PacketUI] Invalid OnClickContext '{componentPacket.OnClickContext}' " +
                $"for component {elementIndex} ({componentPacket.GetType().Name}) " +
                $"in window '{state.Tag}'.";
            Debug.LogError(message);
            throw new InvalidOperationException(message);
        }

        StringPairPacket[] inputValues = ClickContextResolver.CollectInputValues(inputRoot);

        _networkService.Send(new ElementClickPacket(state.Tag, elementIndex, inputValues));
    }

    private void OnPresentationStateChanged(WorldPresentationSnapshot snapshot)
    {
        if (!ShouldHoldWindowUpdates())
        {
            FlushPendingWindowUpdates();
        }
    }

    // Без состояния мира (хост окон в сцене меню) держать окна нечего: любое
    // окно показывается сразу.
    private bool ShouldHoldWindowUpdates() =>
        _presentationState != null &&
        _presentationState.HasPublishedView &&
        _presentationState.Current.Phase is not (WorldPresentationPhase.Stable or WorldPresentationPhase.Failed);

    /// Закрыть все окна, не отписываясь от потока команд. Разрыв транспорта
    /// (GatewayWindowProcessor) гасит окна, оставшиеся от сессии, которая уже
    /// мертва: сервер после переподключения отрисовывает окна заново.
    public void CloseAllWindows()
    {
        if (ShouldHoldWindowUpdates())
        {
            _pendingWindowCommands.Enqueue(CloseAllWindows);
            return;
        }

        foreach (ServerWindowState state in _openWindows)
        {
            state.Binding?.Dispose();
            _uiInputManager.PopModal(state.Overlay);
            state.Overlay.RemoveFromHierarchy();
        }

        _openWindows.Clear();
        _scrollByTag.Clear();
        _commands.SetServerWindowVisibility(false);
    }

    private void FlushPendingWindowUpdates()
    {
        if (_isFlushingWindowCommands)
        {
            return;
        }

        _isFlushingWindowCommands = true;
        try
        {
            while (_pendingWindowCommands.Count > 0 && !ShouldHoldWindowUpdates())
            {
                _pendingWindowCommands.Dequeue().Invoke();
            }
        }
        finally
        {
            _isFlushingWindowCommands = false;
        }
    }
}
