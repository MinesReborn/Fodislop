#nullable enable

using System;
using MinesServer.Networking.Client.Packets.Actions;
using MinesServer.Networking.Client.Packets.Chat;
using MinesServer.Networking.Client.Packets.GUI;
using UnityEngine.UIElements;

namespace Kern.UI.HUD;

public sealed class PlayerHUDPopups
{
    // Серверного GUI-пакета «открыть консоль» в протоколе нет: сервер
    // перехватывает локальное сообщение "console", не рассылая его другим
    // игрокам, и открывает консольное окно с табами ОБЩИЕ/МОДЕРАТОР/АДМИН
    // по правам игрока.
    private const string MConsoleLocalChatCommand = "console";

    private readonly Action<SuicidePacket> _sendSuicide;
    private readonly Action<OpenHelpClickPacket> _sendHelpRequest;
    private readonly Action<OpenBuildingsClickPacket> _sendBuildingsRequest;
    private readonly Action<OpenClanClickPacket> _sendClanRequest;
    private readonly Action<SendLocalChatMessagePacket> _sendLocalChat;

    public PlayerHUDPopups(
        Action<SuicidePacket> sendSuicide,
        Action<OpenHelpClickPacket> sendHelpRequest,
        Action<OpenBuildingsClickPacket> sendBuildingsRequest,
        Action<OpenClanClickPacket> sendClanRequest,
        Action<SendLocalChatMessagePacket> sendLocalChat)
    {
        _sendSuicide = sendSuicide;
        _sendHelpRequest = sendHelpRequest;
        _sendBuildingsRequest = sendBuildingsRequest;
        _sendClanRequest = sendClanRequest;
        _sendLocalChat = sendLocalChat;
    }

    public void Initialize(VisualElement root)
    {
        // «Респаун» — серверный диалог возврата: кнопка шлёт SuicidePacket,
        // сервер открывает окно «Возвращение на респаун» — смерть на
        // привязанной точке или сброс до федеральной.
        Button respawnButton = root.Q<Button>("RespawnButton") ??
            throw new InvalidOperationException("[PlayerHUD] RespawnButton is missing from PlayerHUD.uxml.");
        respawnButton.clicked += () => _sendSuicide(new SuicidePacket());

        // «Мои здания» и FAQ — серверные страницы: кнопки шлют OpenBuildingsClickPacket (27)
        // и OpenHelpClickPacket (18); сервер отвечает окном через
        // ServerWindowPresenter. Локальные попапы из UXML удалены.
        Button buildingsButton = root.Q<Button>("BuildingsButton") ??
            throw new InvalidOperationException("[PlayerHUD] BuildingsButton is missing from PlayerHUD.uxml.");
        buildingsButton.clicked += () => _sendBuildingsRequest(new OpenBuildingsClickPacket());

        // Кланы — серверная страница: «КЛАНЫ» в верхнем ряду (.sys-btn) шлёт
        // OpenClanClickPacket; окно списка кланов (вступление) собирает сервер и
        // рендерит ServerWindowPresenter. Одноимённая иконка клана у полоски
        // здоровья (.clan-btn) привязана в PlayerHUDView и открывает окно
        // собственного клана — сюда её ловить нельзя.
        Button clansButton = root.Query<Button>("ClanButton")
            .Where(button => button.classList.Contains("sys-btn"))
            .First() ?? throw new InvalidOperationException("[PlayerHUD] Clans .sys-btn is missing from PlayerHUD.uxml.");
        clansButton.clicked += () => _sendClanRequest(new OpenClanClickPacket());

        Button faqButton = root.Q<Button>("FaqButton") ??
            throw new InvalidOperationException("[PlayerHUD] FaqButton is missing from PlayerHUD.uxml.");
        faqButton.clicked += () => _sendHelpRequest(new OpenHelpClickPacket());

        // MConsole — серверная консоль: открытие через локальный чат "console"
        // (см. MConsoleLocalChatCommand). Окно рендерится существующим
        // ServerWindowPresenter, вкладки собирает сервер по правам игрока.
        Button mconsoleButton = root.Q<Button>("MConsoleButton") ??
            throw new InvalidOperationException("[PlayerHUD] MConsoleButton is missing from PlayerHUD.uxml.");
        mconsoleButton.clicked += () =>
            _sendLocalChat(new SendLocalChatMessagePacket(MConsoleLocalChatCommand));
    }
}
