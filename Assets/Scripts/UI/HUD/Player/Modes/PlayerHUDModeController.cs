#nullable enable

using System;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using MinesServer.Networking.Client.Packets.Actions;
using UnityEngine.UIElements;

using Kern.UI.Tooltips;

namespace Kern.UI.HUD;

internal sealed class PlayerHUDModeController : IDisposable
{
    private readonly ILocalPlayerState _localPlayer;
    private readonly ILocalizationService _loc;
    private readonly INetworkService? _networkService;

    private Button? _autoDigButton;
    private Button? _friendlyFireButton;

    public PlayerHUDModeController(ILocalPlayerState localPlayer, ILocalizationService loc, INetworkService? networkService = null)
    {
        _localPlayer = localPlayer;
        _loc = loc;
        _networkService = networkService;
    }

    public void Initialize(VisualElement root, Tooltip tooltip)
    {
        _autoDigButton = root.Q<Button>("AutoDigButton") ??
            throw new InvalidOperationException("[PlayerHUD] AutoDigButton is missing from PlayerHUD.uxml.");
        _autoDigButton.clicked += ToggleAutoDig;

        Tooltip.AttachTo(_autoDigButton, () => _loc.Get("hud.tooltip.autodig"), tooltip);

        _friendlyFireButton = root.Q<Button>("FriendlyFireButton") ??
            throw new InvalidOperationException("[PlayerHUD] FriendlyFireButton is missing from PlayerHUD.uxml.");
        _friendlyFireButton.clicked += ToggleFriendlyFire;

        Tooltip.AttachTo(_friendlyFireButton, () => _loc.Get("hud.tooltip.friendly_fire"), tooltip);

        var player = _localPlayer.Current;
        if (player != null)
        {
            player.OnAutoDigChanged += UpdateAutoDigButton;
            UpdateAutoDigButton(player.AutoDig);

            player.OnFriendlyFireChanged += UpdateFriendlyFireButton;
            UpdateFriendlyFireButton(player.FriendlyFire);
        }
    }

    public void ToggleAutoDig()
    {
        var player = _localPlayer.Current;
        if (player != null)
        {
            player.AutoDig = !player.AutoDig;
            // Серверу уходит ToggleAutoDigPacket, он подтверждает пакетом
            // AutoMineStatePacket (тот же путь, что у хоткея E).
            _networkService?.SendAction(new ToggleAutoDigPacket());
        }
    }

    // Дружественный огонь: сервер флипает PlayerOwnClanAgression и подтверждает
    // FriendlyFireStatePacket — бегунок встаёт по факту, как у автокопания.
    public void ToggleFriendlyFire()
    {
        var player = _localPlayer.Current;
        if (player != null)
        {
            _networkService?.SendAction(new ToggleFriendlyFirePacket());
        }
    }

    // Подпись постоянная («Автокопание»), состояние — бегунок переключателя (макет: .toggle[aria-pressed])
    public void UpdateAutoDigButton(bool enabled) => _autoDigButton?.EnableInClassList("is-on", enabled);

    public void UpdateFriendlyFireButton(bool enabled) => _friendlyFireButton?.EnableInClassList("is-on", enabled);

    public void Dispose()
    {
        var player = _localPlayer.Current;
        if (player != null)
        {
            player.OnAutoDigChanged -= UpdateAutoDigButton;
            player.OnFriendlyFireChanged -= UpdateFriendlyFireButton;
        }
    }
}
