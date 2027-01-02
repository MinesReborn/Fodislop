#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Cysharp.Threading.Tasks;
using MinesServer.Data;
using UnityEngine.Networking;

namespace Kern.Update;

// Адреса релиза на сервере и загрузка по ним: манифест с подписью целиком,
// файлы — в versions/<номер>.downloading с докачкой после обрыва.
internal sealed class ReleaseDownloader
{
    public const int RequestTimeoutSeconds = 30;

    /// <summary>
    /// Байты ответа не длиннее предела. Сетевая ошибка и более длинный ответ —
    /// исключение; его разбирает вызывающий.
    /// </summary>
    public async UniTask<byte[]> FetchBytesAsync(string url, int limitBytes, CancellationToken cancellationToken)
    {
        using var handler = new BoundedBufferHandler(limitBytes);
        using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, handler, null);
        request.timeout = RequestTimeoutSeconds;
        await AwaitAsync(request, cancellationToken);
        EnsureSuccess(request, handler.LimitExceeded);
        return handler.ToArray();
    }

    /// <summary>
    /// Дописывает файл до размера из манифеста, начиная с того места, где
    /// оборвалась прошлая попытка. Несовпадение манифесту — исключение.
    /// <paramref name="onStarted"/> получает обработчик запроса — по нему читают
    /// принятые байты, пока файл качается.
    /// </summary>
    public async UniTask DownloadFileAsync(
        string url,
        string path,
        long size,
        CancellationToken cancellationToken,
        Action<FileDownloadHandler>? onStarted = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        long existing = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (existing > size)
        {
            File.Delete(path);
            existing = 0;
        }

        using var handler = new FileDownloadHandler(path, existing, size);
        onStarted?.Invoke(handler);
        using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, handler, null);
        request.timeout = RequestTimeoutSeconds;
        if (handler.RangeRequested)
        {
            request.SetRequestHeader("Range", "bytes=" + existing + "-");
        }

        try
        {
            await AwaitAsync(request, cancellationToken);
        }
        finally
        {
            handler.Close();
        }

        // 206 — сервер продолжил с места обрыва, 200 — прислал заново целиком.
        EnsureSuccess(request, handler.LimitExceeded);
        long status = request.responseCode;
        long length = new FileInfo(path).Length;
        if ((status != (long)HttpStatusCode.OK && status != (long)HttpStatusCode.PartialContent) || length != size)
        {
            throw new ReleaseDownloadException(
                $"Файл пришёл не целиком (статус {status}, {length} из {size} байт): {url}",
                status);
        }
    }

    public static string ManifestUrl(string baseUrl, string platform) =>
        Base(baseUrl) + Uri.EscapeDataString(platform) + "/" + ClientReleaseManifest.ManifestFileName;

    public static string SignatureUrl(string baseUrl, string platform) =>
        Base(baseUrl) + Uri.EscapeDataString(platform) + "/" + ClientReleaseManifest.SignatureFileName;

    public static string FileUrl(string baseUrl, string platform, string relativePath) =>
        Base(baseUrl) + Uri.EscapeDataString(platform) + "/" + ClientReleaseManifest.FilesDirectoryName + "/" +
        string.Join("/", relativePath.Split('/').Select(Uri.EscapeDataString));

    // Завершающий слэш базовому адресу гарантирует сервер; клиент не зависит от него.
    private static string Base(string baseUrl) => baseUrl.EndsWith("/", StringComparison.Ordinal) ? baseUrl : baseUrl + "/";

    // Ожидание прерывается исключением при любом неудачном результате, поэтому
    // статус и текст ошибки читаются из запроса после него.
    private static async UniTask AwaitAsync(UnityWebRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await request.SendWebRequest().WithCancellation(cancellationToken);
        }
        catch (UnityWebRequestException)
        {
        }
    }

    private static void EnsureSuccess(UnityWebRequest request, bool limitExceeded)
    {
        if (limitExceeded || request.result != UnityWebRequest.Result.Success)
        {
            throw new ReleaseDownloadException(
                $"Запрос не удался ({request.error}, статус {request.responseCode}): {request.url}",
                request.responseCode);
        }
    }
}
