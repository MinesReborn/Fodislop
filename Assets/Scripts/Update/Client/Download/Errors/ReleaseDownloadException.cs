#nullable enable

using System;
using MinesServer.Data;

namespace Kern.Update;

/// <summary>Сервер не отдал то, что просили, или сеть оборвалась.</summary>
public sealed class ReleaseDownloadException : Exception
{
    /// <param name="statusCode">HTTP-статус ответа; 0 — ответа не было.</param>
    public ReleaseDownloadException(string message, long statusCode, Exception? inner = null)
        : base($"{message} [HTTP {statusCode}]", inner)
    {
    }
}

/// <summary>Обновление не прошло; код уходит на сервер и выбирает текст для игрока.</summary>
public sealed class ReleaseUpdateException : Exception
{
    public ReleaseUpdateException(ClientUpdateFailure failure, string message, Exception? inner = null)
        : base(message, inner)
    {
        Failure = failure;
    }

    public ClientUpdateFailure Failure { get; }
}
