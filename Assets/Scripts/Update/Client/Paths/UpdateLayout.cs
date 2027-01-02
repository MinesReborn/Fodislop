#nullable enable

using System;
using System.Globalization;
using System.IO;

namespace Kern.Update;

/// <summary>
/// Раскладка самообновляемой установки. В корне игры лежат лаунчер, файлы
/// «current» и «previous» с номерами версий, а сами версии — в
/// versions/<номер>/. Рабочие файлы никогда не меняются на месте: новая версия
/// складывается рядом, и переключение — одна атомарная запись «current».
/// </summary>
public readonly record struct VersionedLayout(string Root, int Version);

/// <summary>
/// Распознаёт раскладку по каталогу исполняемого файла игры: это
/// versions/<номер>/ внутри корня. Сборка, запущенная из обычной папки
/// (Build/Windows), раскладкой не считается — в ней самообновление выключено.
/// Без Unity: путь передаётся, чтобы проверяться тестами.
/// </summary>
public static class UpdateLayout
{
    public const string VersionsDirectoryName = "versions";
    public const string LauncherFileName = "Kern.Launcher.exe";
    public const string CurrentFileName = "current";
    public const string PreviousFileName = "previous";
    public const string StateDirectoryName = "_update";

    /// <summary>null — исполняемый файл лежит не в versions/<номер>/.</summary>
    public static VersionedLayout? Resolve(string executableDirectory)
    {
        string directory = Path.GetFullPath(executableDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? versions = Path.GetDirectoryName(directory);
        if (versions is null
            || !string.Equals(Path.GetFileName(versions), VersionsDirectoryName, StringComparison.OrdinalIgnoreCase)
            || !TryParseVersion(Path.GetFileName(directory), out int version))
        {
            return null;
        }

        string? root = Path.GetDirectoryName(versions);
        return root is null ? null : new VersionedLayout(root, version);
    }

    public static bool TryParseVersion(string? text, out int version) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version > 0;
}
