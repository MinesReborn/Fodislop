#nullable enable

using System;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Update;

/// <summary>
/// Идентификатор платформы в манифесте релиза. Пусто — самообновление на этой
/// платформе не делается: клиент только сообщает об обновлении.
/// </summary>
public static class ClientReleasePlatformId
{
    private static readonly Lazy<string> s_current = new(Resolve);

    public static string Current => s_current.Value;

    private static string Resolve() =>
        Application.platform == RuntimePlatform.WindowsPlayer && Environment.Is64BitProcess
            ? ClientReleasePlatform.WindowsX64
            : string.Empty;
}
