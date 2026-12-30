#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kern.Update;

/// <summary>Что открыть: исполняемый файл версии и командная строка игры.</summary>
public readonly record struct Launch(string FileName, string Arguments);

// Решение лаунчера без процесса и окна. Лежит в Kern.Update и собирается в лаунчер
// (tools/launcher) из тех же исходников, что раскладка и состояние.
internal static class LauncherLogic
{
    public const string WaitArgument = "--wait";

    /// <summary>Клиент обязан уложиться: затянул — считаем его зависшим и стартуем всё равно.</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Аргументы лаунчера: --wait &lt;pid&gt; и остальное — командная строка игры,
    /// которая уходит новой версии как есть.
    /// </summary>
    public static (int WaitProcessId, IReadOnlyList<string> GameArguments) SplitArguments(string[] arguments)
    {
        int waitProcessId = 0;
        var game = new List<string>(arguments.Length);
        for (int i = 0; i < arguments.Length; i++)
        {
            if (waitProcessId == 0 && IsWait(arguments, i, out int parsed))
            {
                waitProcessId = parsed;
                i++;
                continue;
            }

            game.Add(arguments[i]);
        }

        return (waitProcessId, game);
    }

    private static bool IsWait(string[] arguments, int index, out int processId)
    {
        processId = 0;
        return index + 1 < arguments.Length
            && string.Equals(arguments[index], WaitArgument, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(arguments[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out processId)
            && processId > 0;
    }

    /// <summary>
    /// Полный разбор запуска. Ожидание уходящего клиента — прежде всяких
    /// решений: пока оно не закончилось, сбоем считается только обрыв самого
    /// ожидания. null — открыть нечего.
    /// </summary>
    public static Launch? Plan(string root, string[] arguments, Action<int> waitForExit, Action<string> log)
    {
        var store = new ReleaseStore(root);
        (int waitProcessId, IReadOnlyList<string> gameArguments) = SplitArguments(arguments);
        if (waitProcessId > 0)
        {
            waitForExit(waitProcessId);
        }

        int current = store.ReadCurrent();
        int version = store.BeginLaunch();
        if (!store.HasGame(version))
        {
            log("Версии игры нет на месте: " + store.VersionsDirectory);
            return null;
        }

        if (version != current)
        {
            log("«current» = " + current + ", открыта версия " + version + ": сбои на старте или версии нет на месте.");
        }

        return new Launch(store.GameExecutable(version), CommandLineText.Build(gameArguments));
    }
}
