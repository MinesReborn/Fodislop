#nullable enable

using System;
using System.IO;
using UnityEngine;

namespace Kern.Update;

/// <summary>
/// Каталоги самообновления. Папка игры — та же, что корень данных игрока
/// (PlayerDataRoot): рядом с исполняемым файлом.
/// </summary>
public static class UpdatePaths
{
    public static string GameDirectory => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

    /// <summary>Имя каталога данных сборки (например, «Kern_Data»).</summary>
    public static string DataDirectoryName => Path.GetFileName(Application.dataPath);
}
