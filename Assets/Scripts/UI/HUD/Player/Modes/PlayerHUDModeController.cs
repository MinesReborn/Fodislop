#nullable enable

using System;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Localization;
using MinesServer.Networking.Client.Packets.Actions;
using UnityEngine.UIElements;

using Kern.UI.Settings;
using Kern.UI.Tooltips;

namespace Kern.UI.HUD;

internal sealed class PlayerHUDModeController : IDisposable
{
    private readonly ILocalPlayerState _localPlayer;
    private readonly ILocalizationService _loc;
    private readonly Kern.Core.Interfaces.IClientConfigManager _clientConfig;
    private readonly INetworkService? _networkService;

    private Button? _autoDigButton;
    private Button? _friendlyFireButton;
    private Button? _movementAssistButton;
    private Label? _autoDigKeyLabel;
    private Label? _friendlyFireKeyLabel;
    private Label? _movementAssistKeyLabel;

    public PlayerHUDModeController(
        ILocalPlayerState localPlayer,
        ILocalizationService loc,
        Kern.Core.Interfaces.IClientConfigManager clientConfig,
        INetworkService? networkService = null)
    {
        _localPlayer = localPlayer;
        _loc = loc;
        _clientConfig = clientConfig;
        _networkService = networkService;

        // Бейджи клавиш следят за живым конфигом: переназначил в «Управлении» —
        // чип на HUD показывает новую клавишу (событие, не per-frame опрос).
        clientConfig.Changed += RefreshKeyBadges;
    }

    public void Initialize(VisualElement root, Tooltip tooltip)
    {
        _movementAssistButton = root.Q<Button>("MovementAssistButton") ??
            throw new InvalidOperationException("[PlayerHUD] MovementAssistButton is missing from PlayerHUD.uxml.");
        _movementAssistButton.clicked += ToggleMovementAssist;

        Tooltip.AttachTo(_movementAssistButton, () => _loc.Get("hud.tooltip.movement_assist"), tooltip);

        _autoDigButton = root.Q<Button>("AutoDigButton") ??
            throw new InvalidOperationException("[PlayerHUD] AutoDigButton is missing from PlayerHUD.uxml.");
        _autoDigButton.clicked += ToggleAutoDig;

        Tooltip.AttachTo(_autoDigButton, () => _loc.Get("hud.tooltip.autodig"), tooltip);

        _friendlyFireButton = root.Q<Button>("FriendlyFireButton") ??
            throw new InvalidOperationException("[PlayerHUD] FriendlyFireButton is missing from PlayerHUD.uxml.");
        _friendlyFireButton.clicked += ToggleFriendlyFire;

        Tooltip.AttachTo(_friendlyFireButton, () => _loc.Get("hud.tooltip.friendly_fire"), tooltip);

        _autoDigKeyLabel = root.Q<Label>("AutoDigKey");
        _friendlyFireKeyLabel = root.Q<Label>("FriendlyFireKey");
        _movementAssistKeyLabel = root.Q<Label>("MovementAssistKey");
        RefreshKeyBadges();

        var player = _localPlayer.Current;
        if (player != null)
        {
            player.OnAutoDigChanged += UpdateAutoDigButton;
            UpdateAutoDigButton(player.AutoDig);

            player.OnFriendlyFireChanged += UpdateFriendlyFireButton;
            UpdateFriendlyFireButton(player.FriendlyFire);

            player.OnMovementAssistChanged += UpdateMovementAssistButton;
            UpdateMovementAssistButton(player.MovementAssist);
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

    // Помощь в движении — клиентская настройка (InterfaceSettings.MovementAssist),
    // её шагобороты читают живой конфиг; сеттер сохраняет и уведомляет HUD,
    // поэтому клавиша Q и клик бегут через одно свойство.
    public void ToggleMovementAssist()
    {
        var player = _localPlayer.Current;
        if (player != null)
        {
            player.MovementAssist = !player.MovementAssist;
        }
    }

    // Подпись постоянная («Автокопание»), состояние — бегунок переключателя (макет: .toggle[aria-pressed])
    public void UpdateAutoDigButton(bool enabled) => _autoDigButton?.EnableInClassList("is-on", enabled);

    public void UpdateFriendlyFireButton(bool enabled) => _friendlyFireButton?.EnableInClassList("is-on", enabled);

    public void UpdateMovementAssistButton(bool enabled) => _movementAssistButton?.EnableInClassList("is-on", enabled);

    // Бейджи клавиш следят за живым конфигом: переназначил в «Управлении» —
    // чип на HUD показывает новую клавишу. Вызывается из Initialize и по
    // Changed конфига, запись — только по факту изменения (кэш имён).
    public void RefreshKeyBadges()
    {
        InterfaceSettings settings = _clientConfig.Config.Interface;
        SetKeyBadge(_autoDigKeyLabel, settings.KeyAutoDig);
        SetKeyBadge(_friendlyFireKeyLabel, settings.KeyFriendlyFire);
        SetKeyBadge(_movementAssistKeyLabel, settings.KeyMovementAssist);
    }

    private void SetKeyBadge(Label? badge, string keyName)
    {
        if (badge != null)
        {
            badge.text = SettingsKeyActions.Format(_loc, keyName);
        }
    }

    public void Dispose()
    {
        var player = _localPlayer.Current;
        if (player != null)
        {
            player.OnAutoDigChanged -= UpdateAutoDigButton;
            player.OnFriendlyFireChanged -= UpdateFriendlyFireButton;
            player.OnMovementAssistChanged -= UpdateMovementAssistButton;
        }

        _clientConfig.Changed -= RefreshKeyBadges;
    }
}
