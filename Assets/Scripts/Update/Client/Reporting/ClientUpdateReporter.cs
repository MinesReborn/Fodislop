#nullable enable

using System;
using Kern.Core.Interfaces;
using MinesServer.Data;
using MinesServer.Networking.Client.Packets.Connection;

namespace Kern.Update;

// Отчёты о стадии обновления на сервер: смена стадии — сразу, прогресс — не
// чаще двух секунд. Сервер показывает их во вкладке администратора.
internal sealed class ClientUpdateReporter
{
    private static readonly TimeSpan s_minInterval = TimeSpan.FromSeconds(2);

    private readonly INetworkService _network;
    private ClientUpdatePhase _lastPhase = ClientUpdatePhase.Idle;
    private long _nextReportTicks;

    public ClientUpdateReporter(INetworkService network)
    {
        _network = network;
    }

    public void Reset()
    {
        _lastPhase = ClientUpdatePhase.Idle;
        _nextReportTicks = 0;
    }

    public void Report(int version, ClientUpdatePhase phase, int percent, ClientUpdateFailure failure)
    {
        long now = DateTime.UtcNow.Ticks;
        if (phase == _lastPhase && now < _nextReportTicks)
        {
            return;
        }

        _lastPhase = phase;
        _nextReportTicks = now + s_minInterval.Ticks;
        _network.Send(new ClientUpdateStatePacket(
            (ushort)version,
            phase,
            (byte)Math.Max(0, Math.Min(percent, ClientUpdateStatePacket.MaxProgressPercent)),
            failure));
    }
}
