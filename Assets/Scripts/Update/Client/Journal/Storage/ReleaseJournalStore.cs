#nullable enable

using System;
using System.IO;
using MinesServer.Data;
using Newtonsoft.Json;

namespace Kern.Update;

/// <summary>Чтение и атомарная запись журнала применения релиза.</summary>
public static class ReleaseJournalStore
{
    private const string TemporarySuffix = ".tmp";

    private const string BrokenSuffix = ".broken";

    /// <summary>
    /// null — журнала нет. Не разбирается или ведёт мимо папки игры — тоже
    /// null: продолжать по такому нельзя, он убирается в сторону, чтобы не
    /// разбираться заново на каждом запуске.
    /// </summary>
    public static ReleaseJournal? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            ReleaseJournal journal = JsonConvert.DeserializeObject<ReleaseJournal>(File.ReadAllText(path))
                ?? throw new JsonException("Журнал пуст.");
            if (journal.Steps is null)
            {
                throw new JsonException("В журнале нет списка шагов.");
            }

            foreach (ReleaseStep step in journal.Steps)
            {
                if (step is null || !ClientReleaseManifestCodec.IsSafeRelativePath(step.Path))
                {
                    throw new JsonException($"В журнале недопустимый путь: {step?.Path}");
                }

                if (!Enum.IsDefined(typeof(ReleaseStepKind), step.Kind))
                {
                    throw new JsonException($"В журнале неизвестный вид шага: {step.Path}");
                }
            }

            return journal;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or
                                           ArgumentException or IOException or UnauthorizedAccessException)
        {
            TryMoveAside(path);
            return null;
        }
    }

    public static void Save(ReleaseJournal journal, string path)
    {
        string temporary = path + TemporarySuffix;
        File.WriteAllText(temporary, JsonConvert.SerializeObject(journal));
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
        catch (Exception exception) when (exception is PlatformNotSupportedException or IOException)
        {
            // Файловая система без атомарной замены: окно между удалением и
            // записью JournalStore не закрывает, оборванная запись читается
            // как «журнала нет» и продолжается новым применением.
            File.Delete(path);
            File.Move(temporary, path);
        }
    }

    public static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            File.Delete(path + BrokenSuffix);
            File.Move(path, path + BrokenSuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Не вышло — журнал прочитается снова при следующем запуске.
        }
    }
}
