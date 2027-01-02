#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using MinesServer.Data;

namespace Kern.Update;

// Половина хранилища, работающая с манифестом релиза: план загрузки, сверка
// файлов и постановка версии на место.
public sealed partial class ReleaseStore
{
    public string StagedPath(int version, string relativePath) =>
        Path.Combine(DownloadingDirectory(version), ReleaseFiles.ToLocalPath(relativePath));

    /// <summary>Что скачать: файлы манифеста, которых у версии нет или которые с ним не совпали.</summary>
    public List<ClientReleaseFile> Plan(ClientReleaseManifest manifest)
    {
        var pending = new List<ClientReleaseFile>(manifest.Files.Count);
        foreach (ClientReleaseFile file in manifest.Files)
        {
            if (!IsStagedCurrent(manifest.Version, file))
            {
                pending.Add(file);
            }
        }

        return pending;
    }

    /// <summary>
    /// Файл версии на месте и совпадает с манифестом. Учтён и случай, когда
    /// версия уже встала на место, а переключение оборвалось: тогда качать
    /// заново нечего.
    /// </summary>
    public bool IsStagedCurrent(int version, ClientReleaseFile file) =>
        MatchesExactly(InstalledPath(version, file.Path), file) || MatchesLenient(StagedPath(version, file.Path), file);

    /// <summary>Сколько ещё скачать: без готового файла в versions/<номер>.downloading.</summary>
    public long PendingBytes(int version, List<ClientReleaseFile> files)
    {
        long total = 0;
        foreach (ClientReleaseFile file in files)
        {
            if (!IsStagedCurrent(version, file))
            {
                total += file.Size;
            }
        }

        return total;
    }

    /// <summary>
    /// Ставит версию на место: каждый её файл сверяется с манифестом, и
    /// каталог переименовывается из .downloading в versions/<номер>. Уже
    /// стоящая версия (прошлая попытка до переключения) сверяется так же;
    /// не совпавшая заменяется.
    /// </summary>
    public void Finalize(int version, ClientReleaseManifest manifest)
    {
        string final = VersionDirectory(version);
        if (Directory.Exists(final) && IsComplete(final, manifest))
        {
            ReleaseFiles.DeleteDirectoryQuietly(DownloadingDirectory(version));
            return;
        }

        string downloading = DownloadingDirectory(version);
        if (!Directory.Exists(downloading) || !IsComplete(downloading, manifest))
        {
            throw new ReleaseApplyException($"Релиз {version} скачан не целиком.");
        }

        ReleaseFiles.DeleteDirectoryQuietly(final);
        Directory.CreateDirectory(VersionsDirectory);
        Directory.Move(downloading, final);
    }

    private string InstalledPath(int version, string relativePath) =>
        Path.Combine(VersionDirectory(version), ReleaseFiles.ToLocalPath(relativePath));

    private bool IsComplete(string directory, ClientReleaseManifest manifest)
    {
        foreach (ClientReleaseFile file in manifest.Files)
        {
            if (!MatchesExactly(Path.Combine(directory, ReleaseFiles.ToLocalPath(file.Path)), file))
            {
                return false;
            }
        }

        return true;
    }

    // Строго: файл на месте, размер и хеш те же; не читается — считается неверным.
    private static bool MatchesExactly(string path, ClientReleaseFile file)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length != file.Size)
            {
                return false;
            }

            return string.Equals(ClientReleaseManifestCodec.ComputeSha256Hex(path), file.Sha256, StringComparison.Ordinal);
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
        {
            return false;
        }
    }

    // Для докачки: размер расходится — файл точно другой, качать заново; не
    // читается (держит антивирус) — считается тем же, чтобы не перекачивать.
    // Перед переключением тот же файл пройдёт строгую сверку.
    private static bool MatchesLenient(string path, ClientReleaseFile file)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length != file.Size)
            {
                return false;
            }

            return string.Equals(ClientReleaseManifestCodec.ComputeSha256Hex(path), file.Sha256, StringComparison.Ordinal);
        }
        catch (Exception exception) when (ReleaseFiles.IsFileError(exception))
        {
            return true;
        }
    }
}
