#nullable enable

using System;
using System.Globalization;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using MinesServer.Networking.Client.Packets.Chat;
using UnityEngine;
using UnityEngine.UIElements;

namespace Kern.UI.Chat;

/// <summary>
/// Пикер цвета сообщений в окне чата: поповер со свотчами палитры
/// (<see cref="ChatColorPalette"/>) и строкой-превью «Ник: текст». Клик по
/// свотчу шлёт <see cref="ChangeChatColorPacket"/> — сервер красит выбранным
/// цветом и ник, и текст будущих сообщений и запоминает Account.ChatColor.
/// Выбор кэшируется в конфиге интерфейса: по нему поповер подсвечивает
/// свотч до первого ответа сервера.
/// </summary>
internal sealed class GlobalChatColorPresenter
{
    private readonly INetworkService _networkService;
    private readonly ILocalizationService _localization;
    private readonly IClientConfigManager _clientConfig;
    private readonly Action _closeChatList;
    private ChatViewElements? _view;
    private int _chosenCode = ChatColorPalette.NotChosen;

    public GlobalChatColorPresenter(
        INetworkService networkService,
        ILocalizationService localization,
        IClientConfigManager clientConfig,
        Action closeChatList)
    {
        _networkService = networkService;
        _localization = localization;
        _clientConfig = clientConfig;
        _closeChatList = closeChatList;
    }

    public bool IsColorPopOpen => _view?.ColorPop?.style.display == DisplayStyle.Flex;

    public void BindView(ChatViewElements view)
    {
        _view = view;
        _chosenCode = _clientConfig.Config?.Interface.ChatColor ?? ChatColorPalette.NotChosen;
        if (view.ColorButton != null)
        {
            view.ColorButton.clicked += ToggleColorPop;
        }
    }

    public void UnbindView() => _view = null;

    // Кнопка палитры: открыть поповер (закрыв список каналов) или закрыть
    public void ToggleColorPop()
    {
        if (IsColorPopOpen)
        {
            CloseColorPop();
            return;
        }

        _closeChatList();
        RenderColorPop();
        SetColorPopShown(true);
    }

    public void CloseColorPop() => SetColorPopShown(false);

    private void SetColorPopShown(bool shown)
    {
        if (_view?.ColorPop != null)
        {
            _view.ColorPop.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    // Сетка свотчей пересобирается целиком: дёшево (12 кнопок), а так выбранный
    // и превью всегда согласованы с _chosenCode (образец — RenderChatList)
    private void RenderColorPop()
    {
        if (_view?.ColorGrid == null)
        {
            return;
        }

        VisualElement grid = _view.ColorGrid;
        grid.Clear();
        foreach (ChatColorPalette.Entry entry in ChatColorPalette.Entries)
        {
            ChatColorPalette.Entry captured = entry;
            var swatch = new Button { tooltip = _localization.Get(captured.NameKey) };
            swatch.AddToClassList("chat-color-swatch");
            // Цвет — класс кнопки (паттерн WorldMapPinLayer.ColorClass: фон
            // задают правила .chat-color--cN в Chat.uss, литералы дублируют
            // таблицу ChatColorPalette)
            swatch.AddToClassList(ChatColorClass(captured.Code));
            swatch.EnableInClassList("is-on", captured.Code == _chosenCode);
            swatch.clicked += () => ChooseColor(captured);
            grid.Add(swatch);
        }

        RefreshPreview();
    }

    private void ChooseColor(ChatColorPalette.Entry entry)
    {
        _chosenCode = entry.Code;
        UpdateCachedColor(entry.Code);
        try
        {
            _networkService.Send(new ChangeChatColorPacket(System.Drawing.Color.FromArgb(entry.Argb)));
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[GlobalChatUI] Не удалось сменить цвет чата: {exception}");
        }

        RenderColorPop();
    }

    private void UpdateCachedColor(int code)
    {
        try
        {
            _clientConfig.UpdateSection(
                config => config.Interface,
                settings => settings.ChatColor = code);
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[GlobalChatUI] Не удалось запомнить цвет чата: {exception}");
        }
    }

    // Превью: строка «Ник: текст» тем же форматом, каким ляжет в ленту; цвет
    // ещё не выбирали — превью пустое (сервер умолчанию известен только ему)
    private void RefreshPreview()
    {
        if (_view?.ColorPreview == null)
        {
            return;
        }

        ChatColorPalette.Entry? chosen = FindEntry(_chosenCode);
        if (chosen is not { } entry)
        {
            _view.ColorPreview.text = string.Empty;
            return;
        }

        _view.ColorPreview.text = ChatMessageFormatter.FormatColorPreview(
            System.Drawing.Color.FromArgb(entry.Argb),
            _localization.Get("chat.color.preview_nick"),
            _localization.Get("chat.color.preview_text"));
    }

    private static ChatColorPalette.Entry? FindEntry(int code)
    {
        foreach (ChatColorPalette.Entry entry in ChatColorPalette.Entries)
        {
            if (entry.Code == code)
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>Класс цвета свотча — правила .chat-color--cN в Chat.uss
    /// (образец — WorldMapPinLayer.ColorClass).</summary>
    private static string ChatColorClass(int code) =>
        "chat-color--c" + code.ToString(CultureInfo.InvariantCulture);
}
