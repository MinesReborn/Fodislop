#nullable enable

using System;
using System.IO;
using UnityEngine;

namespace Kern.Update;

/// <summary>
/// Где игра установлена. Папка сборки — родитель каталога данных Unity
/// (Kern_Data); по ней распознаётся раскладка самообновления.
/// </summary>
public static class UpdatePaths
{
    /// <summary>Каталог исполняемого файла игры (рядом с Kern_Data).</summary>
    public static string ExecutableDirectory =>
        Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

    /// <summary>null — игра запущена не из versions/<номер>/: самообновление выключено.</summary>
    public static VersionedLayout? Layout { get; } = UpdateLayout.Resolve(ExecutableDirectory);
}
