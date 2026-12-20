#nullable enable

using System;
using System.Net;
using Kern.Core;
using Kern.Core.Interfaces;
using MinesServer.Networking.Connection;
using UnityEngine;

namespace Kern.Networking.Connection;

public sealed class ConnectionTransportFactory
{
    private readonly IClientConfigManager _clientConfigManager;

    public ConnectionTransportFactory(IClientConfigManager clientConfigManager)
    {
        _clientConfigManager = clientConfigManager;
    }

    public IServerConnection Create()
    {
        ClientConfig? config = _clientConfigManager.Config ??
            throw new InvalidOperationException(
                "[Connection] Client config is not initialized yet; it must be loaded before opening a connection.");

        ConnectionSettings settings = config.Connection;
        if (!ConnectionTransportConfig.TryResolveEndpoint(
                settings.ServerHost,
                settings.ServerPort,
                out IPAddress address,
                out int port))
        {
            throw new InvalidOperationException(
                $"[Connection] Invalid server endpoint '{settings.ServerHost}:{settings.ServerPort}' in client config. " +
                "Expected a valid host/IP and a port in [1, 65535].");
        }

        Debug.Log(
            $"[Connection] Transport: ManagedTcpConnection {address}:{port} (fallback transport, NetCoreServer receive-loop is broken).");
        return new ManagedTcpConnection(address, port);
    }
}
