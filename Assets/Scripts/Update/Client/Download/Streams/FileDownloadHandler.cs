#nullable enable

using System;
using System.IO;
using System.Threading;
using UnityEngine.Networking;

namespace Kern.Update;

// Пишет ответ в файл по мере прихода, продолжая с уже скачанного: докачка
// без буферизации файла в памяти. Callbacks приходят из сети, поэтому
// принятый объём читается только через Interlocked.
internal sealed class FileDownloadHandler : DownloadHandlerScript
{
    private readonly FileStream _stream;
    private readonly long _limit;
    private long _received;

    public FileDownloadHandler(string path, long existingLength, long limit)
        : base(new byte[64 * 1024])
    {
        _limit = limit;
        _stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 64 * 1024);
        _stream.Seek(existingLength, SeekOrigin.Begin);
        _received = existingLength;
        RangeRequested = existingLength > 0;
    }

    /// <summary>Докачка: серверу отправлен Range с уже имеющимся объёмом.</summary>
    public bool RangeRequested { get; }

    /// <summary>Принятые байты файла, включая доставшиеся от прошлой попытки; для живого прогресса.</summary>
    public long Received => Interlocked.Read(ref _received);

    /// <summary>Ответ длиннее файла из манифеста.</summary>
    public bool LimitExceeded { get; private set; }

    protected override void ReceiveContentLengthHeader(ulong contentLength)
    {
        // Сервер не понял Range и прислал файл целиком: начинаем с начала.
        if (RangeRequested && (long)contentLength == _limit)
        {
            _stream.SetLength(0);
            _stream.Seek(0, SeekOrigin.Begin);
            Interlocked.Exchange(ref _received, 0);
        }
    }

    protected override bool ReceiveData(byte[] data, int dataLength)
    {
        if (LimitExceeded)
        {
            return false;
        }

        if (_received + dataLength > _limit)
        {
            LimitExceeded = true;
            return false;
        }

        _stream.Write(data, 0, dataLength);
        Interlocked.Add(ref _received, dataLength);
        return true;
    }

    public void Close() => _stream.Dispose();
}
