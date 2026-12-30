#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Kern.Update;

// Перезапуск установки через лаунчер: тот читает «current» и запускает
// версию, на которую установка переключена. Лаунчеру передаётся идентификатор
// уходящего процесса — он ждёт его выхода (клиент до последнего держит свои
// файлы и сохраняет данные) и только затем стартует.
internal static class LauncherStart
{
    public const string WaitArgument = "--wait";

    // internal: проверяется редакторскими тестами.
    internal static string BuildArguments(int waitProcessId, IReadOnlyList<string> arguments)
    {
        var commandLine = new List<string>(arguments.Count + 2)
        {
            WaitArgument,
            waitProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        commandLine.AddRange(arguments);
        return CommandLineText.Build(commandLine);
    }

    /// <summary>Аргументы запуска игры без имени исполняемого файла: их перезапуск передаёт новой версии.</summary>
    internal static IReadOnlyList<string> GameArguments()
    {
        string[] arguments = Environment.GetCommandLineArgs();
        if (arguments.Length <= 1)
        {
            return Array.Empty<string>();
        }

        var forwarded = new string[arguments.Length - 1];
        Array.Copy(arguments, 1, forwarded, 0, forwarded.Length);
        return forwarded;
    }

    public static bool TryStart(string launcherPath, int waitProcessId, IReadOnlyList<string> arguments) =>
        File.Exists(launcherPath) && TryStart(launcherPath, BuildArguments(waitProcessId, arguments));

    /// <summary>Напрямую, мимо лаунчера — когда его нет в установке.</summary>
    public static bool TryStartExecutable(string path, IReadOnlyList<string> arguments) =>
        File.Exists(path) && TryStart(path, CommandLineText.Build(arguments));

    private static bool TryStart(string fileName, string arguments)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(fileName) ?? string.Empty,
            });
            return process is not null;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or
                                           FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
