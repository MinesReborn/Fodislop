#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using MinesServer.Data;

namespace Kern.Update;

// Файлы папки игры: соответствие путей манифеста и диска, сверка файла с
// манифестом, обход каталогов без ссылок и удаление, которое не считается
// ошибкой, если файл держит другая программа, — уберётся при следующей уборке.
internal static class ReleaseFiles
{
    public static string ToLocalPath(string relativePath) =>
        relativePath.Replace('/', Path.DirectorySeparatorChar);

    public static string ToRelativePath(string gameDirectory, string fullPath) =>
        fullPath.Substring(gameDirectory.Length + 1).Replace(Path.DirectorySeparatorChar, '/');

    // Размер расходится — файл точно другой, хешировать незачем. Прочитать не
    // удалось (держит другая программа) — считаем, что тот: перезакладывать
    // его не нужно.
    public static bool Matches(string path, long size, string sha256)
    {
        if (!HasSize(path, size))
        {
            return false;
        }

        try
        {
            return string.Equals(ClientReleaseManifestCodec.ComputeSha256Hex(path), sha256, StringComparison.Ordinal);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return true;
        }
    }

    public static IEnumerable<string> EnumerateFiles(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            string[] files;
            string[] directories;
            try
            {
                files = Directory.GetFiles(current);
                directories = Directory.GetDirectories(current);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                continue;
            }

            foreach (string file in files)
            {
                yield return file;
            }

            // Ссылка ведёт мимо папки игры: туда не ходим.
            foreach (string child in directories)
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                {
                    pending.Push(child);
                }
            }
        }
    }

    public static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            // Не вышло — уберётся при следующей уборке.
        }
    }

    public static void DeleteDirectoryQuietly(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Держит антивирус или другая копия клиента: уберётся при следующей уборке.
        }
    }

    public static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or NotSupportedException or
            System.Security.SecurityException;

    private static bool HasSize(string path, long size)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length == size;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return false;
        }
    }
}
