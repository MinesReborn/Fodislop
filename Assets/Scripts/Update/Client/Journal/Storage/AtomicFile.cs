#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Kern.Update;

/// <summary>
/// Атомарная запись маленького файла: во временное имя, затем замена на
/// месте. Читатель видит либо прежнее содержимое, либо новое — обрыв в любой
/// точке не оставляет наполовину записанного файла. Так пишутся указатели
/// установки («current», «previous») и её состояние.
/// </summary>
internal static class AtomicFile
{
    private const string TemporarySuffix = ".tmp";

    public static void Write(string path, int number) =>
        WriteText(path, number.ToString(CultureInfo.InvariantCulture));

    public static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + TemporarySuffix;
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        Replace(temporary, path);
    }

    public static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + TemporarySuffix;
        File.Copy(source, temporary, overwrite: true);
        Replace(temporary, destination);
    }

    private static void Replace(string temporary, string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Replace(temporary, path, null);
            }
            else
            {
                File.Move(temporary, path);
            }
        }
        catch (PlatformNotSupportedException)
        {
            // Файловая система без атомарной замены: окно между удалением и
            // переименованием не закрыть, но указатель читается и в прежнем
            // виде (файл уже удалён — «нет указателя», лаунчер берёт старшую
            // версию), и в новом.
            File.Delete(path);
            File.Move(temporary, path);
        }
    }
}
