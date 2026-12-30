#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace Kern.Update;

// Как клиент закрывается, когда установку переключило обновление: лаунчер
// ждёт выхода процесса, поэтому затянувшийся выход обрывается.
internal static class UpdateProcess
{
    private const int GraceSeconds = 5;

    private static Timer? s_killer;

    /// <summary>Обычный выход: клиент успевает сохранить данные; затянулся — жёстко.</summary>
    public static void Quit()
    {
        Application.Quit();
        s_killer ??= new Timer(state => Kill(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        s_killer.Change(TimeSpan.FromSeconds(GraceSeconds), Timeout.InfiniteTimeSpan);
    }

    private static void Kill()
    {
        try
        {
            Process.GetCurrentProcess().Kill();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            // Не вышло — остаётся обычный выход, уже запрошенный выше.
        }
    }
}
