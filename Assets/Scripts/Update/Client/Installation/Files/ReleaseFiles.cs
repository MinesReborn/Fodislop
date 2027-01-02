#nullable enable

using System;
using System.IO;

namespace Kern.Update;

// Файлы каталога версии: соответствие путей манифеста и диска и удаление,
// которое не считается ошибкой, если файл держит другая программа, — уберётся
// при следующей уборке. Без манифеста: эту сборку использует и лаунчер.
internal static class ReleaseFiles
{
    public static string ToLocalPath(string relativePath) =>
        relativePath.Replace('/', Path.DirectorySeparatorChar);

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
}
