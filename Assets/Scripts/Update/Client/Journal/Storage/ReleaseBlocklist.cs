#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Kern.Update;

/// <summary>
/// Версии, которые приложение не ставит само: новая версия трижды падала
/// на старте, и клиент вернулся к прежней. Повтор — только по кнопке игрока.
/// </summary>
public static class ReleaseBlocklist
{
    public const string FileName = "failed.json";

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
        if (!File.Exists(path))
        {
            return new List<int>();
        }

        try
        {
            return JsonConvert.DeserializeObject<List<int>>(File.ReadAllText(path)) ?? new List<int>();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or
                                           ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new List<int>();
        }
    }

    private static void Write(string path, List<int> versions)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonConvert.SerializeObject(versions));
    }
}
