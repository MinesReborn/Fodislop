#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Cysharp.Threading.Tasks;
using MinesServer.Data;

namespace Kern.Update;

// Доставляет релиз в versions/<номер>.downloading: манифест с подписью и
// файлы по плану — тремя рабочими, с повторами; каждый скачанный файл
// сверяется с манифестом.
internal sealed class ReleaseFetcher
{
    private const int DownloadWorkers = 3;
    private const int MaxConsecutiveNetworkFailures = 3;
    private const int MaxSignatureBytes = 1024;

    private readonly ReleaseDownloader _downloader;
    private readonly ReleaseStore _store;

    public ReleaseFetcher(ReleaseDownloader downloader, ReleaseStore store)
    {
        _downloader = downloader;
        _store = store;
    }

    // Подпись проверяется до разбора JSON: манифест без подписи доверенного ключа не читается.
    public async UniTask<ClientReleaseManifest> FetchManifestAsync(string baseUrl, int target, CancellationToken cancellationToken)
    {
        string platform = ClientReleasePlatformId.Current;
        byte[] document = await _downloader.FetchBytesAsync(
            ReleaseDownloader.ManifestUrl(baseUrl, platform),
            ClientReleaseManifestCodec.MaxDocumentBytes,
            cancellationToken);
        byte[] signature = await _downloader.FetchBytesAsync(
            ReleaseDownloader.SignatureUrl(baseUrl, platform),
            MaxSignatureBytes,
            cancellationToken);
        ClientReleaseManifest manifest;
        try
        {
            manifest = ClientReleaseManifestCodec.ParseVerified(
                document,
                signature,
                ClientReleaseManifestCodec.ParsePublicKey(ReleaseSigningKey.PublicKeyJson));
        }
        catch (Exception exception) when (exception is ClientReleaseFormatException or CryptographicException or ArgumentException)
        {
            throw new ReleaseUpdateException(
                ClientUpdateFailure.ManifestRejected,
                $"Манифест релиза {target} не прошёл проверку: {exception.Message}",
                exception);
        }

        if (manifest.Version != target || manifest.Platform != platform)
        {
            throw new ReleaseUpdateException(
                ClientUpdateFailure.ManifestRejected,
                $"Манифест другой версии или платформы: {manifest.Version} {manifest.Platform}, ждали {target} {platform}.");
        }

        return manifest;
    }

    /// <summary>Докачивает недостающее; onProgress — процент (0–100) после каждого файла.</summary>
    public async UniTask DownloadAsync(
        string baseUrl,
        int target,
        List<ClientReleaseFile> files,
        Action<int> onProgress,
        CancellationToken cancellationToken)
    {
        ReleaseStore store = _store;
        string platform = ClientReleasePlatformId.Current;
        var queue = new Queue<ClientReleaseFile>(files);
        long total = queue.Sum(file => file.Size);
        long done = 0;
        int networkFailures = 0;
        bool stopped = false;

        async UniTask Worker()
        {
            while (!stopped && queue.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ClientReleaseFile file = queue.Dequeue();
                try
                {
                    bool staged = await UniTask.RunOnThreadPool(
                        () => store.IsStagedCurrent(target, file),
                        cancellationToken: cancellationToken);
                    if (!staged)
                    {
                        await DownloadFileAsync(file);
                    }
                }
                catch (Exception)
                {
                    stopped = true;
                    throw;
                }

                networkFailures = 0;
                done += file.Size;
                onProgress(total > 0 ? (int)(done * 100 / total) : 100);
            }
        }

        // Скачанное сверяется с манифестом. Сбой сети в трёх файлах подряд — сервер
        // раздачи недоступен, дальше пробовать бессмысленно.
        async UniTask DownloadFileAsync(ClientReleaseFile file)
        {
            string path = store.StagedPath(target, file.Path);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await _downloader.DownloadFileAsync(
                        ReleaseDownloader.FileUrl(baseUrl, platform, file.Path),
                        path,
                        file.Size,
                        cancellationToken);
                    bool intact = await UniTask.RunOnThreadPool(
                        () => store.IsStagedCurrent(target, file),
                        cancellationToken: cancellationToken);
                    if (!intact)
                    {
                        throw new ReleaseUpdateException(
                            ClientUpdateFailure.FileCorrupted,
                            $"Файл не совпал с манифестом: {file.Path}");
                    }

                    return;
                }
                catch (Exception exception) when (exception is ReleaseDownloadException or IOException or UnauthorizedAccessException)
                {
                    ReleaseFiles.DeleteQuietly(path);
                    if (++networkFailures >= MaxConsecutiveNetworkFailures)
                    {
                        throw new ReleaseUpdateException(
                            ClientUpdateFailure.ManifestUnavailable,
                            $"Сервер не отдаёт файл релиза: {file.Path}",
                            exception);
                    }

                    await UniTask.Delay(TimeSpan.FromSeconds(attempt), cancellationToken: cancellationToken);
                }
            }
        }

        await UniTask.WhenAll(Enumerable.Range(0, DownloadWorkers).Select(_ => Worker()));
    }
}
