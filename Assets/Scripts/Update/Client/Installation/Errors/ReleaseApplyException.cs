#nullable enable

using System;

namespace Kern.Update;

/// <summary>Применение релиза не прошло: файл не переименовать, скачанное потеряно.</summary>
public sealed class ReleaseApplyException : Exception
{
    public ReleaseApplyException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
