#nullable enable

using Kern.Core.Interfaces;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets.World;

namespace Kern.Networking.Processing;

public sealed class VisualPacketProcessor : IPacketProcessor<VisualPacket>
{
    private readonly IServerVisualEffectService _visualService;
    private readonly ILocalPlayerState _localPlayer;
    public VisualPacketProcessor(
    IServerVisualEffectService visualService,
    ILocalPlayerState localPlayer)
    {
        _visualService = visualService;
        _localPlayer = localPlayer;
    }

    public void Process(VisualPacket packet)
    {
        // Подтверждением копания служит сам факт Bz от своего бота: сервер
        // отвечает эффектом на каждую принятую попытку, но клетку эффекта
        // вычисляет как «клетку перед собой» по своей позиции и направлению,
        // которые при активном движении расходятся с клиентским предсказанием.
        // Сравнение по клетке оставляло ожидание висеть навсегда. Bz чужих
        // роботов подтверждением не является.
        if (packet.EffectType == VisualEffect.Bz &&
            _localPlayer.Current is { } local && local.BotId == packet.TargetBotId)
        {
            local.ConfirmDigAction();
        }

        _visualService.PlayEffect(packet);
    }
}
