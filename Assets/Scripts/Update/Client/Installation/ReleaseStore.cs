#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Kern.Update;

// Версии игры лежат рядом: versions/<номер>/. Обновление складывает новую
// версию в versions/<номер>.downloading, сверяет каждый файл с манифестом и
// одним переименованием ставит на место. Переключение установки — атомарная
// запись «current»; рабочие файлы на месте не меняются никогда. Прежняя версия
// остаётся целой, пока новая не докажет, что запускается, поэтому откат —
// тоже одна запись указателя.
//
// Эта половина не зависит от формата манифеста: её собирает и лаунчер
// (tools/launcher), который начинает работу раньше клиента.
public sealed partial class ReleaseStore
{
    public const string DownloadingSuffix = ".downloading";
    public const string GameExecutableName = "Kern.exe";
    public const int MaxFailedAttempts = 3;

    private const string ProbeFileName = ".write-probe";
    private const string LauncherConfigExtension = ".config";

    public ReleaseStore(string root)
    {
        Root = Path.GetFullPath(root);
        VersionsDirectory = Path.Combine(Root, UpdateLayout.VersionsDirectoryName);
        LauncherPath = Path.Combine(Root, UpdateLayout.LauncherFileName);
        CurrentPath = Path.Combine(Root, UpdateLayout.CurrentFileName);
        PreviousPath = Path.Combine(Root, UpdateLayout.PreviousFileName);
        StatePath = Path.Combine(Root, UpdateLayout.StateDirectoryName, UpdateState.FileName);
        BlocklistPath = Path.Combine(Root, UpdateLayout.StateDirectoryName, ReleaseBlocklist.FileName);
    }

    public string Root { get; }

    public string VersionsDirectory { get; }

    public string LauncherPath { get; }

    public string CurrentPath { get; }

    public string PreviousPath { get; }

    public string StatePath { get; }

    public string BlocklistPath { get; }

    public string VersionDirectory(int version) =>
        Path.Combine(VersionsDirectory, version.ToString(CultureInfo.InvariantCulture));

    /// <summary>Версия, которую ещё докачивают: на место она встаёт одним переименованием.</summary>
    public string DownloadingDirectory(int version) => VersionDirectory(version) + DownloadingSuffix;

    public string GameExecutable(int version) => Path.Combine(VersionDirectory(version), GameExecutableName);

    public bool HasGame(int version) => File.Exists(GameExecutable(version));

    public UpdateState? LoadState() => UpdateStateStore.Load(StatePath);

    public void SaveState(UpdateState state) => UpdateStateStore.Save(state, StatePath);

    /// <summary>Номер в «current»; 0 — файла нет или он не читается (лаунчер тогда берёт прежнюю или старшую версию).</summary>
    public int ReadCurrent() => ReadVersion(CurrentPath);

    public int ReadPrevious() => ReadVersion(PreviousPath);

    /// <summary>Каталог версий доступен для записи: иначе и загрузку начинать нечего.</summary>
    public bool IsWritable()
    {
        try
        {
            Directory.CreateDirectory(VersionsDirectory);
            string probe = Path.Combine(VersionsDirectory, ProbeFileName);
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

    /// <summary>Свободно на томе установки; -1, если узнать не удалось.</summary>
    public long FreeBytes()
    {
        try
        {
            string? root = Path.GetPathRoot(Root);
            return root is null ? -1 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception) || exception is ArgumentNullException)
        {
            return -1;
        }
    }

    /// <summary>Загрузки остальных версий: недокачанные прежде релизы больше не нужны.</summary>
    public void DeleteOtherDownloading(int keepVersion)
    {
        string keepName = Path.GetFileName(DownloadingDirectory(keepVersion));
        foreach (string directory in DownloadingDirectories())
        {
            if (!string.Equals(Path.GetFileName(directory), keepName, StringComparison.OrdinalIgnoreCase))
            {
                ReleaseFiles.DeleteDirectoryQuietly(directory);
            }
        }
    }

    /// <summary>
    /// Переключает установку на версию, стоящую в versions/<номер>. Порядок
    /// записей рассчитан на обрыв в любой точке: лаунчер, состояние и
    /// «previous» идут до «current», поэтому пока «current» не сменился,
    /// ничего не изменилось; после — новая версия либо докажет, что
    /// запускается, либо установка вернётся к «previous».
    /// </summary>
    public void SwitchTo(int version, int previousVersion)
    {
        if (!HasGame(version))
        {
            throw new ReleaseApplyException($"Релиз {version} не на месте.");
        }

        // Лаунчер обновляется вместе с версией; в этот момент он не запущен.
        ReplaceLauncher(version);
        UpdateStateStore.Save(new UpdateState { Unconfirmed = version }, StatePath);
        if (previousVersion > 0 && previousVersion != version && Directory.Exists(VersionDirectory(previousVersion)))
        {
            AtomicFile.Write(PreviousPath, previousVersion);
        }
        else
        {
            ReleaseFiles.DeleteQuietly(PreviousPath);
        }

        AtomicFile.Write(CurrentPath, version);
    }

    /// <summary>
    /// Лаунчер начинает запуск и выясняет, какую версию открыть. Неподтверждённая
    /// версия, чей прошлый запуск оборвался сбоем, получает попытку; после
    /// третьей подряд она попадает в блок-лист, а установка возвращается к
    /// «previous». Версии нет на месте — прежняя, затем старшая из стоящих.
    /// </summary>
    public int BeginLaunch()
    {
        int current = ReadCurrent();
        int previous = ReadPrevious();
        if (current > 0 && LoadState() is { } pending && pending.Unconfirmed == current)
        {
            if (pending.Running)
            {
                pending.Attempts++;
            }

            if (pending.Attempts >= MaxFailedAttempts)
            {
                bool hasFallback = previous > 0 && previous != current && HasGame(previous);
                RollBack(current, hasFallback ? previous : current);
                return hasFallback ? previous : current;
            }

            pending.Running = true;
            SaveState(pending);
        }

        if (HasGame(current))
        {
            return current;
        }

        if (HasGame(previous))
        {
            return previous;
        }

        List<int> installed = InstalledVersions();
        return installed.Count > 0 ? installed[installed.Count - 1] : 0;
    }

    /// <summary>
    /// Версия доказала, что запускается: прежняя больше не нужна, её файлы
    /// убираются. keepVersion — версия, скачанная, но ещё не включённая: её
    /// трогать нельзя, к ней вернутся по кнопке игрока.
    /// </summary>
    public void Confirm(int version, int keepVersion = 0)
    {
        UpdateStateStore.Delete(StatePath);
        ReleaseFiles.DeleteQuietly(PreviousPath);
        foreach (int other in InstalledVersions())
        {
            if (other != version && other != keepVersion)
            {
                ReleaseFiles.DeleteDirectoryQuietly(VersionDirectory(other));
            }
        }
    }

    /// <summary>Версия не запускается: установка возвращается к прежней, неудачная — в блок-лист.</summary>
    public void RollBack(int failedVersion, int fallbackVersion)
    {
        ReleaseBlocklist.Add(BlocklistPath, failedVersion);
        AtomicFile.Write(CurrentPath, fallbackVersion);
        ReleaseFiles.DeleteQuietly(PreviousPath);
        UpdateStateStore.Delete(StatePath);
        if (failedVersion != fallbackVersion)
        {
            ReleaseFiles.DeleteDirectoryQuietly(VersionDirectory(failedVersion));
        }
    }

    /// <summary>
    /// Убирает лишнее: версии старше работающей, на которые никто не указывает,
    /// и чужие недокачанные загрузки. Новее работающей не трогает: там либо
    /// скачанный релиз, ждущий переключения, либо загрузка, которую продолжат
    /// с места.
    /// </summary>
    public void Sweep(int keepVersion)
    {
        if (!Directory.Exists(VersionsDirectory))
        {
            return;
        }

        var keep = new HashSet<int> { ReadCurrent(), ReadPrevious(), LoadState()?.Unconfirmed ?? 0 };
        foreach (string directory in Directory.GetDirectories(VersionsDirectory))
        {
            string name = Path.GetFileName(directory);
            bool downloading = name.EndsWith(DownloadingSuffix, StringComparison.OrdinalIgnoreCase);
            string versionName = downloading
                ? name.Substring(0, name.Length - DownloadingSuffix.Length)
                : name;
            if (!UpdateLayout.TryParseVersion(versionName, out int version)
                || version >= keepVersion
                || keep.Contains(version))
            {
                continue;
            }

            ReleaseFiles.DeleteDirectoryQuietly(directory);
        }
    }

    /// <summary>Версии, стоящие на месте: versions/<номер>/ без учёта недокачанных, по возрастанию.</summary>
    public List<int> InstalledVersions()
    {
        var versions = new List<int>();
        if (!Directory.Exists(VersionsDirectory))
        {
            return versions;
        }

        foreach (string directory in Directory.GetDirectories(VersionsDirectory))
        {
            if (UpdateLayout.TryParseVersion(Path.GetFileName(directory), out int version))
            {
                versions.Add(version);
            }
        }

        versions.Sort();
        return versions;
    }

    private void ReplaceLauncher(int version)
    {
        string source = Path.Combine(VersionDirectory(version), UpdateLayout.LauncherFileName);
        if (!File.Exists(source))
        {
            // В релизе нет лаунчера — в корне остаётся прежний.
            return;
        }

        AtomicFile.Copy(source, LauncherPath);
        string config = source + LauncherConfigExtension;
        if (File.Exists(config))
        {
            AtomicFile.Copy(config, LauncherPath + LauncherConfigExtension);
        }
    }

    private IEnumerable<string> DownloadingDirectories()
    {
        if (!Directory.Exists(VersionsDirectory))
        {
            return Enumerable.Empty<string>();
        }

        return Directory.GetDirectories(VersionsDirectory)
            .Where(directory => Path.GetFileName(directory).EndsWith(DownloadingSuffix, StringComparison.OrdinalIgnoreCase));
    }

    private static int ReadVersion(string path)
    {
        try
        {
            return File.Exists(path) && UpdateLayout.TryParseVersion(File.ReadAllText(path).Trim(), out int version)
                ? version
                : 0;
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
        {
            return 0;
        }
    }
}
