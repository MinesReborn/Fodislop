#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MinesServer.Data;

namespace Kern.Update;

// Применяет подписанный релиз к папке игры. Пока клиент работает, он держит
// свои файлы открытыми, поэтому файлы перемещает не он: помощник (cmd) ждёт
// выхода процесса и раскладывает по списку — прежний файл в резерв
// (<путь>.old), скачанный на его место. Журнал пишется до запуска помощника;
// состояние каждого шага вычисляется по диску, поэтому оборванное применение
// возобновляется со следующего запуска, а неудача откатывается тем же путём:
// резерв возвращается на место, новое уходит в корзину.
public sealed class ReleaseInstaller
{
    public const string RootDirectoryName = "_update";
    public const string OldSuffix = ".old";
    public const string TrashDirectoryName = "trash";
    public const string StagingFilesDirectoryName = ClientReleaseManifest.FilesDirectoryName;

    private const string MonoRuntimeDirectoryName = "MonoBleedingEdge";
    private const string ProbeFileName = ".write-probe";

    private readonly string _dataDirectoryName;

    public ReleaseInstaller(string gameDirectory, string dataDirectoryName)
    {
        GameDirectory = Path.GetFullPath(gameDirectory);
        _dataDirectoryName = dataDirectoryName;
        RootDirectory = Path.Combine(GameDirectory, RootDirectoryName);
        JournalPath = Path.Combine(RootDirectory, ReleaseJournal.FileName);
        BlocklistPath = Path.Combine(RootDirectory, ReleaseBlocklist.FileName);
    }

    public string GameDirectory { get; }

    public string RootDirectory { get; }

    public string JournalPath { get; }

    public string BlocklistPath { get; }

    private string TrashDirectory => Path.Combine(RootDirectory, TrashDirectoryName);

    public string StagingDirectory(int version) =>
        Path.Combine(RootDirectory, version.ToString(CultureInfo.InvariantCulture));

    public string StagedPath(int version, string relativePath) =>
        Path.Combine(StagingDirectory(version), StagingFilesDirectoryName, ReleaseFiles.ToLocalPath(relativePath));

    public string TargetPath(string relativePath) => Path.Combine(GameDirectory, ReleaseFiles.ToLocalPath(relativePath));

    public string BackupPath(string relativePath) => TargetPath(relativePath) + OldSuffix;

    public ReleaseJournal? LoadJournal() => ReleaseJournalStore.Load(JournalPath);

    public void SaveJournal(ReleaseJournal journal) => ReleaseJournalStore.Save(journal, JournalPath);

    /// <summary>Папка игры доступна для записи: иначе и загрузку начинать нечего.</summary>
    public bool IsWritable()
    {
        try
        {
            Directory.CreateDirectory(RootDirectory);
            string probe = Path.Combine(RootDirectory, ProbeFileName);
            using (File.Create(probe))
            {
            }

            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
        {
            return false;
        }
    }

    /// <summary>Свободно на томе игры; -1, если узнать не удалось.</summary>
    public long FreeBytes()
    {
        try
        {
            string? root = Path.GetPathRoot(GameDirectory);
            return root is null ? -1 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception) || exception is ArgumentNullException)
        {
            return -1;
        }
    }

    /// <summary>
    /// Что сделать с папкой игры, чтобы в ней оказался релиз: заменить
    /// изменившееся, добавить недостающее, убрать лишнее из каталогов сборки.
    /// Файлы игрока (конфиг, карты, кэши) манифест не упоминает — не трогаются.
    /// </summary>
    public List<ReleaseStep> Plan(ClientReleaseManifest manifest)
    {
        var steps = new List<ReleaseStep>(manifest.Files.Count);
        var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ClientReleaseFile file in manifest.Files)
        {
            shipped.Add(file.Path);
            string target = TargetPath(file.Path);
            if (ReleaseFiles.Matches(target, file.Size, file.Sha256))
            {
                continue;
            }

            steps.Add(new ReleaseStep
            {
                Path = file.Path,
                Kind = File.Exists(target) ? ReleaseStepKind.Replace : ReleaseStepKind.Add,
                Size = file.Size,
                Sha256 = file.Sha256,
            });
        }

        foreach (string stale in EnumerateBuildFiles())
        {
            if (!shipped.Contains(stale) && !File.Exists(TargetPath(stale) + OldSuffix))
            {
                steps.Add(new ReleaseStep { Path = stale, Kind = ReleaseStepKind.Remove });
            }
        }

        return steps;
    }

    /// <summary>Скачанный файл на месте и совпадает с манифестом.</summary>
    public bool IsStagedCurrent(int version, ReleaseStep step) =>
        ReleaseFiles.Matches(StagedPath(version, step.Path), step.Size, step.Sha256);

    /// <summary>Сколько ещё скачать: замены и добавления без готового файла в staging.</summary>
    public long PendingBytes(int version, List<ReleaseStep> steps)
    {
        long total = 0;
        foreach (ReleaseStep step in steps)
        {
            if (step.Kind != ReleaseStepKind.Remove && !IsStagedCurrent(version, step))
            {
                total += step.Size;
            }
        }

        return total;
    }

    /// <summary>Staging остальных версий: недокачанные прежде релизы больше не нужны.</summary>
    public void DeleteOtherStaging(int keepVersion)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return;
        }

        foreach (string directory in Directory.GetDirectories(RootDirectory))
        {
            if (int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out int version) &&
                version != keepVersion)
            {
                ReleaseFiles.DeleteDirectoryQuietly(directory);
            }
        }
    }

    /// <summary>
    /// Журнал применения: замены и добавления вперёд, удаления лишних — в
    /// конце, чтобы неудача на замене не успела тронуть лишнее.
    /// </summary>
    public ReleaseJournal Begin(int version, List<ReleaseStep> steps)
    {
        var journal = new ReleaseJournal
        {
            Version = version,
            Steps = steps.OrderBy(step => step.Kind == ReleaseStepKind.Remove ? 1 : 0).ToList(),
        };
        SaveJournal(journal);
        return journal;
    }

    /// <summary>
    /// Перемещения, которые ещё предстоит сделать; broken — какой-то шаг уже
    /// невыполним. Размеры на месте не сверяются (verifyInstalled = false),
    /// только когда файлы точно не тронуты: журнал только что записан.
    /// </summary>
    public List<ReleaseMove> PendingApplyMoves(ReleaseJournal journal, bool verifyInstalled, out bool broken)
    {
        broken = false;
        var moves = new List<ReleaseMove>();
        foreach (ReleaseStep step in journal.Steps)
        {
            string target = TargetPath(step.Path);
            string backup = BackupPath(step.Path);
            if (step.Kind == ReleaseStepKind.Remove)
            {
                if (!File.Exists(target))
                {
                    continue;
                }

                if (File.Exists(backup))
                {
                    broken = true;
                }
                else
                {
                    moves.Add(new ReleaseMove(target, backup));
                }

                continue;
            }

            if (verifyInstalled && IsInstalled(step))
            {
                ReleaseFiles.DeleteQuietly(StagedPath(journal.Version, step.Path));
                continue;
            }

            string staged = StagedPath(journal.Version, step.Path);
            if (!File.Exists(staged))
            {
                broken = true;
                continue;
            }

            if (File.Exists(target) && !File.Exists(backup))
            {
                moves.Add(new ReleaseMove(target, backup));
            }

            moves.Add(new ReleaseMove(staged, target));
        }

        return moves;
    }

    /// <summary>Перемещения обратного хода: резерв на место, новое — в корзину.</summary>
    public List<ReleaseMove> PendingRollbackMoves(ReleaseJournal journal)
    {
        var moves = new List<ReleaseMove>();
        for (int index = 0; index < journal.Steps.Count; index++)
        {
            ReleaseStep step = journal.Steps[index];
            string target = TargetPath(step.Path);
            string backup = BackupPath(step.Path);
            if (File.Exists(backup))
            {
                if (File.Exists(target))
                {
                    moves.Add(new ReleaseMove(target, TrashPath(index, step.Path)));
                }

                moves.Add(new ReleaseMove(backup, target));
            }
            else if (step.Kind != ReleaseStepKind.Remove && IsInstalled(step))
            {
                moves.Add(new ReleaseMove(target, TrashPath(index, step.Path)));
            }
        }

        return moves;
    }

    /// <summary>Создать каталоги, куда помощник будет класть файлы: сам он их не создаёт.</summary>
    public static void PrepareDirectories(IEnumerable<ReleaseMove> moves)
    {
        foreach (ReleaseMove move in moves)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
        }
    }

    // На месте тот файл, что в релизе.
    private bool IsInstalled(ReleaseStep step) =>
        ReleaseFiles.Matches(TargetPath(step.Path), step.Size, step.Sha256);

    public void MarkApplied(ReleaseJournal journal)
    {
        journal.Phase = ReleaseJournal.AppliedPhase;
        journal.Attempts = 0;
        journal.Running = false;
        SaveJournal(journal);
    }

    public void MarkRollingBack(ReleaseJournal journal)
    {
        journal.Phase = ReleaseJournal.RollingBackPhase;
        journal.HelperRuns = 0;
        SaveJournal(journal);
    }

    /// <summary>
    /// Новая версия доказала, что запускается: резервы, журнал и staging
    /// убираются. false — какой-то резерв ещё держат, попробуем в следующий раз.
    /// </summary>
    public bool Confirm(ReleaseJournal journal)
    {
        foreach (ReleaseStep step in journal.Steps)
        {
            string backup = BackupPath(step.Path);
            if (!File.Exists(backup))
            {
                continue;
            }

            try
            {
                File.Delete(backup);
            }
            catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
            {
                return false;
            }
        }

        ReleaseJournalStore.Delete(JournalPath);
        ReleaseFiles.DeleteDirectoryQuietly(StagingDirectory(journal.Version));
        UpdateLaunch.DeleteArtifacts(RootDirectory);
        return true;
    }

    /// <summary>Откат доведён до конца: журнал убирается, версия не ставится сама до повторной попытки игрока.</summary>
    public void FinishRollback(ReleaseJournal journal)
    {
        ReleaseJournalStore.Delete(JournalPath);
        ReleaseBlocklist.Add(BlocklistPath, journal.Version);
        ReleaseFiles.DeleteDirectoryQuietly(StagingDirectory(journal.Version));
        ReleaseFiles.DeleteDirectoryQuietly(TrashDirectory);
        UpdateLaunch.DeleteArtifacts(RootDirectory);
    }

    /// <summary>
    /// Уборка после завершённого обновления или сбоя: корзина, staging
    /// прежних версий и, когда журнала нет, — сценарий помощника и резервы,
    /// которые некому убрать.
    /// </summary>
    public void Sweep(int currentVersion)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return;
        }

        ReleaseFiles.DeleteDirectoryQuietly(TrashDirectory);
        ReleaseJournal? journal = LoadJournal();
        foreach (string directory in Directory.GetDirectories(RootDirectory))
        {
            if (int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out int version) &&
                version <= currentVersion &&
                (journal == null || journal.Version != version))
            {
                ReleaseFiles.DeleteDirectoryQuietly(directory);
            }
        }

        if (journal != null)
        {
            return;
        }

        UpdateLaunch.DeleteArtifacts(RootDirectory);
        foreach (string backup in EnumerateBackups())
        {
            ReleaseFiles.DeleteQuietly(TargetPath(backup));
        }
    }

    private string TrashPath(int index, string relativePath) =>
        Path.Combine(TrashDirectory, index.ToString(CultureInfo.InvariantCulture) + "_" + Path.GetFileName(relativePath));

    // Каталоги сборки: <имя>_Data и среда выполнения. Только в них клиент ищет
    // лишнее и свои резервы: данные игрока лежат в корне и манифестом не описываются.
    private IEnumerable<string> EnumerateBuildFiles()
    {
        foreach (string root in BuildRoots())
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string file in ReleaseFiles.EnumerateFiles(root))
            {
                if (!file.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    yield return ReleaseFiles.ToRelativePath(GameDirectory, file);
                }
            }
        }
    }

    private IEnumerable<string> EnumerateBackups()
    {
        string[] rootFiles;
        try
        {
            rootFiles = Directory.GetFiles(GameDirectory, "*" + OldSuffix);
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
        {
            rootFiles = Array.Empty<string>();
        }

        foreach (string file in rootFiles)
        {
            yield return ReleaseFiles.ToRelativePath(GameDirectory, file);
        }

        foreach (string root in BuildRoots())
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string file in ReleaseFiles.EnumerateFiles(root))
            {
                if (file.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    yield return ReleaseFiles.ToRelativePath(GameDirectory, file);
                }
            }
        }
    }

    private string[] BuildRoots() =>
    [
        Path.Combine(GameDirectory, _dataDirectoryName),
        Path.Combine(GameDirectory, MonoRuntimeDirectoryName),
    ];
}
