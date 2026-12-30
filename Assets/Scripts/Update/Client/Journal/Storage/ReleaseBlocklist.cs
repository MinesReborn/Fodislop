#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Kern.Update;

/// <summary>
/// Версии, которые установка не ставит сама: новая версия трижды не дожила
/// до обычного выхода, и установка вернулась к прежней. Повтор — только по
/// кнопке игрока. Файл — по номеру в строке: его ведёт лаунчер без библиотек.
/// </summary>
public static class ReleaseBlocklist
{
    public const string FileName = "blocked";

    public static bool Contains(string path, int version) => Read(path).Contains(version);

    public static void Add(string path, int version)
    {
        List<int> versions = Read(path);
        if (versions.Contains(version))
        {
            return;
        }

        versions.Add(version);
        Write(path, versions);
    }

    public static void Remove(string path, int version)
    {
        List<int> versions = Read(path);
        if (versions.Remove(version))
        {
            Write(path, versions);
        }
    }

    private static List<int> Read(string path)
    {
        var versions = new List<int>();
        if (!File.Exists(path))
        {
            return versions;
        }

        try
        {
            foreach (string line in File.ReadAllLines(path))
            {
                if (UpdateLayout.TryParseVersion(line.Trim(), out int version) && !versions.Contains(version))
                {
                    versions.Add(version);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Не читается — как будто пуст.
        }

        return versions;
    }

    private static void Write(string path, List<int> versions)
    {
        var text = new System.Text.StringBuilder();
        foreach (int version in versions)
        {
            text.Append(version.ToString(CultureInfo.InvariantCulture)).Append(Environment.NewLine);
        }

        AtomicFile.WriteText(path, text.ToString());
    }
}
