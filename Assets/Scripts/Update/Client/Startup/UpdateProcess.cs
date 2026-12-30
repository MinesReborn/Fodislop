#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace Kern.Update;

// Как клиент закрывает себя, когда файлы игры должен переложить помощник.
internal static class UpdateProcess
{
    private const int GraceSeconds = 5;

    private static Timer? s_killer;

    /// <summary>
    /// Жёстко и сразу — в точке запуска, до первой сцены: клиент не должен
    /// успеть открыть данные, которые тут же раскладывает помощник.
    /// </summary>
    public static void Kill()
    {
        try
        {
            Process.GetCurrentProcess().Kill();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Application.Quit();
        }
    }

    /// <summary>Обычный выход: клиент успевает сохранить данные; затянулся — жёстко.</summary>
    public static void Quit()
    {
        Application.Quit();
        s_killer ??= new Timer(state => Kill(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        s_killer.Change(TimeSpan.FromSeconds(GraceSeconds), Timeout.InfiniteTimeSpan);
    }
}
