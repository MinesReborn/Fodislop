#nullable enable

using System;
using System.Net;
using Kern.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Kern.Editor;

public sealed class ProductionServerEndpointValidator : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform is not (BuildTarget.StandaloneWindows64 or BuildTarget.StandaloneOSX))
        {
            return;
        }

        if ((report.summary.options & BuildOptions.Development) != 0)
        {
            return;
        }

        string host = ClientConfigurationDefaults.DefaultServerHost.Trim();
        int port = ClientConfigurationDefaults.DefaultServerPort;

        if (!IsProductionHost(host) || port is < 1 or > 65535)
        {
            throw new BuildFailedException(
                $"Alpha release build requires a public ServerHost/ServerPort; " +
                $"current endpoint is '{host}:{port}'.");
        }
    }

    private static bool IsProductionHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) ||
            string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !IPAddress.TryParse(host, out IPAddress? address) || !IPAddress.IsLoopback(address);
    }
}
