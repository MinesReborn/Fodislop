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
    private readonly List<FileDownloadHandler> _live = new();
    private long _done;

    public ReleaseFetcher(ReleaseDownloader downloader, ReleaseStore store)
    {
        _downloader = downloader;
        _store = store;
    }

    /// <summary>Принятые байты закачки: завершённые файлы целиком плюс пришедшее по открытым запросам.</summary>
    public long ReceivedBytes
    {
        get
        {
            long live = 0;
            foreach (FileDownloadHandler handler in _live)
            {
                live += handler.Received;
            }

            return _done + live;
        }
    }

    /// <summary>Объём закачки по плану; известен с начала <see cref="DownloadAsync"/>.</summary>
    public long TotalBytes { get; private set; }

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

    /// <summary>Докачивает недостающее; прогресс — <see cref="ReceivedBytes"/> от <see cref="TotalBytes"/>.</summary>
    public async UniTask DownloadAsync(
        string baseUrl,
        int target,
        List<ClientReleaseFile> files,
        CancellationToken cancellationToken)
    {
        ReleaseStore store = _store;
        string platform = ClientReleasePlatformId.Current;
        var queue = new Queue<ClientReleaseFile>(files);
        TotalBytes = queue.Sum(file => file.Size);
        _done = 0;
        _live.Clear();
        int networkFailures = 0;
        bool stopped = false;

        async UniTask Worker()
        {
            while (!stopped && queue.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ClientReleaseFile file = queue.Dequeue();
                FileDownloadHandler? handler = null;
                try
                {
                    bool staged = await UniTask.RunOnThreadPool(
                        () => store.IsStagedCurrent(target, file),
                        cancellationToken: cancellationToken);
                    if (!staged)
                    {
                        await DownloadFileAsync(file, live => handler = live);
                    }
                }
                catch (Exception)
                {
                    stopped = true;
                    throw;
                }

                networkFailures = 0;
                _done += file.Size;
                if (handler != null)
                {
                    _live.Remove(handler);
                }
            }
        }

        // Скачанное сверяется с манифестом. Сбой сети в трёх файлах подряд — сервер
        // раздачи недоступен, дальше пробовать бессмысленно.
        async UniTask DownloadFileAsync(ClientReleaseFile file, Action<FileDownloadHandler> onStarted)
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
                        cancellationToken,
                        onStarted);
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
