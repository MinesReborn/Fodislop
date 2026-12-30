#nullable enable

using System;
using System.Globalization;
using System.IO;

namespace Kern.Update;

/// <summary>
/// Чтение и атомарная запись состояния установки. Файл — три строки
/// «имя=значение» (unconfirmed, attempts, running): его читают и клиент,
/// и лаунчер без единой библиотеки, и его видно в блокноте.
/// </summary>
public static class UpdateStateStore
{
    private const string BrokenSuffix = ".broken";

    /// <summary>
    /// null — состояния нет. Не разбирается или противоречит смыслу — тоже
    /// null: продолжать по такому нельзя, он убирается в сторону, чтобы не
    /// разбираться заново на каждом запуске.
    /// </summary>
    public static UpdateState? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var state = new UpdateState();
            bool any = false;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                int equals = line.IndexOf('=');
                if (equals <= 0)
                {
                    throw new FormatException("Строка без «=».");
                }

                string key = line.Substring(0, equals).Trim();
                string value = line.Substring(equals + 1).Trim();
                switch (key)
                {
                    case nameof(UpdateState.Unconfirmed):
                        state.Unconfirmed = ParseNumber(value);
                        break;
                    case nameof(UpdateState.Attempts):
                        state.Attempts = ParseNumber(value);
                        break;
                    case nameof(UpdateState.Running):
                        state.Running = ParseFlag(value);
                        break;
                    default:
                        // Поле более новой раскладки.
                        break;
                }

                any = true;
            }

            return any ? state : throw new FormatException("Состояние пусто.");
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException or
                                           IOException or UnauthorizedAccessException)
        {
            TryMoveAside(path);
            return null;
        }
    }

    public static void Save(UpdateState state, string path) =>
        AtomicFile.WriteText(
            path,
            nameof(UpdateState.Unconfirmed) + "=" + Number(state.Unconfirmed) + Environment.NewLine
            + nameof(UpdateState.Attempts) + "=" + Number(state.Attempts) + Environment.NewLine
            + nameof(UpdateState.Running) + "=" + (state.Running ? "true" : "false") + Environment.NewLine);

    public static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static int ParseNumber(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new FormatException("Ожидалось неотрицательное число: " + text);

    private static bool ParseFlag(string text) => text switch
    {
        "true" => true,
        "false" => false,
        _ => throw new FormatException("Ожидалось true или false: " + text),
    };

    private static void TryMoveAside(string path)
    {
        try
        {
            File.Delete(path + BrokenSuffix);
            File.Move(path, path + BrokenSuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Не вышло — состояние прочитается снова при следующем запуске.
        }
    }
}
