#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Kern.Update;

// Помощник — короткий сценарий cmd и список перемещений. Он единственный
// трогает файлы игры: пока клиент работает, он держит их открытыми, поэтому
// помощник дожидается его выхода и только потом раскладывает файлы. Признак
// выхода — клиент отпустил _update/running.lock: пока он жив, переименовать
// файл нельзя.
internal static class UpdateLaunch
{
    public const string ScriptFileName = "apply.cmd";
    public const string MovesFileName = "moves.txt";
    public const string LockFileName = "running.lock";
    public const string ReleasedLockFileName = "running.chk";

    // Секунд между проверками замка: столько же помощник ждёт выхода клиента.
    private const int MaxWaitSeconds = 60;

    private static FileStream? s_lock;

    public static void DeleteArtifacts(string updateDirectory)
    {
        TryDelete(Path.Combine(updateDirectory, ScriptFileName));
        TryDelete(Path.Combine(updateDirectory, MovesFileName));
        TryDelete(Path.Combine(updateDirectory, LockFileName));
        TryDelete(Path.Combine(updateDirectory, ReleasedLockFileName));
    }

    /// <summary>
    /// Записывает сценарий и список, захватывает замок и запускает помощника.
    /// false — помощник не запустился, файлы не тронуты. С замком другая копия
    /// клиента уже обновляется — тоже false.
    /// </summary>
    public static bool TryStartHelper(ReleaseInstaller installer, IReadOnlyList<ReleaseMove> moves, bool relaunch)
    {
        try
        {
            s_lock ??= new FileStream(
                Path.Combine(installer.RootDirectory, LockFileName),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
            ReleaseInstaller.PrepareDirectories(moves);
            string scriptPath = Path.Combine(installer.RootDirectory, ScriptFileName);
            File.WriteAllText(
                Path.Combine(installer.RootDirectory, MovesFileName),
                BuildMoveList(moves),
                new UTF8Encoding(false));
            File.WriteAllText(scriptPath, BuildScript(installer, relaunch), new UTF8Encoding(false));
            using Process? helper = Process.Start(new ProcessStartInfo(CommandInterpreter)
            {
                Arguments = "/c chcp 65001 >nul & " + CommandLineText.Quote(scriptPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            return helper != null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    private static string CommandInterpreter =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");

    // internal: текст сценария и списка проверяется редакторскими тестами.
    internal static string BuildMoveList(IEnumerable<ReleaseMove> moves)
    {
        var builder = new StringBuilder();
        foreach (ReleaseMove move in moves)
        {
            builder.Append('"').Append(move.From).Append("\" \"").Append(move.To).AppendLine("\"");
        }

        return builder.ToString();
    }

    // Сценарий в UTF-8: интерпретатор запускается с кодовой страницей 65001,
    // иначе путь с буквами языка системы (имя пользователя) читается неверно.
    internal static string BuildScript(ReleaseInstaller installer, bool relaunch)
    {
        var builder = new StringBuilder();
        builder.AppendLine("@echo off");
        builder.AppendLine("setlocal EnableExtensions DisableDelayedExpansion");
        builder.AppendLine("rem Self-update: wait for the game to exit, move files, start the game.");
        builder.AppendLine("set /a TRIES=0");
        builder.AppendLine(":wait");
        builder.Append("move /Y ").Append(Batch(Path.Combine(installer.RootDirectory, LockFileName))).Append(' ')
            .Append(Batch(Path.Combine(installer.RootDirectory, ReleasedLockFileName))).AppendLine(" >nul 2>&1");
        builder.AppendLine("if not errorlevel 1 goto apply");
        builder.AppendLine("set /a TRIES+=1");
        builder.AppendLine("if %TRIES% GEQ " + MaxWaitSeconds + " exit /b 1");
        builder.Append(Ping()).AppendLine(" >nul");
        builder.AppendLine("goto wait");
        builder.AppendLine(":apply");
        builder.Append("for /f \"usebackq eol=| delims=\" %%M in (")
            .Append(Batch(Path.Combine(installer.RootDirectory, MovesFileName))).AppendLine(") do move /Y %%M >nul 2>&1");
        if (relaunch)
        {
            builder.Append("start \"\" /D ").Append(Batch(installer.GameDirectory)).Append(' ')
                .AppendLine(Escape(CommandLineText.Build(Environment.GetCommandLineArgs())));
        }

        return builder.ToString();
    }

    private static string Ping() =>
        "\"" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe") + "\" -n 2 127.0.0.1";

    // В сценарии и в командной строке знак процента раскрывает переменную: он удваивается.
    private static string Batch(string path) => "\"" + Escape(path) + "\"";

    private static string Escape(string text) => text.Replace("%", "%%", StringComparison.Ordinal);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Уберётся при следующей уборке.
        }
    }
}
