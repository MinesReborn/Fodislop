#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Kern.Update;

namespace Kern.Launcher;

// Точка входа лаунчера: всё решение принимает LauncherLogic, здесь только
// ожидание процесса, старт версии и сообщение игроку, если открыть нечего.
internal static class Program
{
    private const string LogFileName = "launcher.log";
    private const int LogLimitBytes = 32 * 1024;

    [STAThread]
    private static int Main(string[] args)
    {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        try
        {
            if (LauncherLogic.Plan(root, args, WaitProcess, message => Log(root, message)) is not { } launch)
            {
                Fail("Ни одной версии игры не нашлось в " + Path.Combine(root, UpdateLayout.VersionsDirectoryName)
                    + ". Переустановите игру.");
                return 2;
            }

            Log(root, "start " + Path.GetFileName(Path.GetDirectoryName(launch.FileName)));
            using Process? process = Process.Start(new ProcessStartInfo(launch.FileName, launch.Arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(launch.FileName) ?? root,
            });
            return process is null ? 1 : 0;
        }
        catch (Exception exception)
        {
            Log(root, "error " + exception.Message);
            Fail("Лаунчер не смог запустить игру: " + exception.Message);
            return 1;
        }
    }

    // Уходящий клиент закрывает свои файлы и сохраняет данные; открывать новую версию раньше нельзя.
    private static void WaitProcess(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            process.WaitForExit((int)LauncherLogic.WaitLimit.TotalMilliseconds);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Процесс уже вышел или недоступен — ждать некого.
        }
    }

    private static void Log(string root, string message)
    {
        try
        {
            string path = Path.Combine(root, UpdateLayout.StateDirectoryName, LogFileName);
            if (File.Exists(path) && new FileInfo(path).Length > LogLimitBytes)
            {
                File.Delete(path);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(
                path,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Журнал — для диагностики, не для работы.
        }
    }

    private static void Fail(string message) =>
        MessageBox.Show(message, "Kern", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
