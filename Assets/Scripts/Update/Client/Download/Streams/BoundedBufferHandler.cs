#nullable enable

using System;
using System.IO;
using System.Net;
using System.Threading;
using UnityEngine.Networking;

namespace Kern.Update;

// Копит ответ в памяти, но не дольше предела: манифест с подписью невелик,
// а более длинный ответ обрывает соединение, а не занимает память.
internal sealed class BoundedBufferHandler : DownloadHandlerScript
{
    private readonly MemoryStream _received = new();
    private readonly long _limit;

    public BoundedBufferHandler(long limit)
        : base(new byte[16 * 1024])
    {
        _limit = limit;
    }

    /// <summary>Ответ длиннее предела.</summary>
    public bool LimitExceeded { get; private set; }

    public byte[] ToArray() => _received.ToArray();

    protected override void ReceiveContentLengthHeader(ulong contentLength)
    {
        LimitExceeded |= (long)contentLength > _limit;
    }

    protected override bool ReceiveData(byte[] data, int dataLength)
    {
        if (LimitExceeded || _received.Length + dataLength > _limit)
        {
            LimitExceeded = true;
            return false;
        }

        _received.Write(data, 0, dataLength);
        return true;
    }
}
