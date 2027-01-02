#nullable enable

using System;
using Kern.Core.Interfaces;
using MinesServer.Networking.Server.Packets.Connection;
using VContainer.Unity;

namespace Kern.Update;

// Сервер назвал актуальную и минимальную версии. Пакет приходит после hello
// и при публикации релиза — в меню и в игре, поэтому подписка на уровне приложения.
public sealed class ClientUpdateProcessor : IStartable, IDisposable
{
    private readonly INetworkService _network;
    private readonly ClientUpdateService _service;

    public ClientUpdateProcessor(INetworkService network, ClientUpdateService service)
    {
        _network = network;
        _service = service;
    }

    public void Start() => _network.Subscribe<ClientUpdateInfoPacket>(Process);

    public void Dispose() => _network.Unsubscribe<ClientUpdateInfoPacket>(Process);

    private void Process(ClientUpdateInfoPacket packet) =>
        _service.RequestUpdate(packet.LatestVersion, packet.MinVersion, packet.BaseUrl);
}
