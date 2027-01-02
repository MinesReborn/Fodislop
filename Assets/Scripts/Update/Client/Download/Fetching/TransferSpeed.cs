#nullable enable

using System;
using System.Diagnostics;

namespace Kern.Update;

// Скорость закачки — скользящая оценка по точкам «принятые байты в момент времени»:
// вес прежней оценки 0,6 сглаживает рывки между завершением большого файла и
// началом следующего. Точки ожидает не чаще, чем меняется счётчик байтов.
internal sealed class TransferSpeed
{
    private const double RetainedShare = 0.6d;

    private double _bytesPerSecond;
    private long _lastBytes = -1;
    private double _lastSeconds;

    public double BytesPerSecond => _bytesPerSecond;

    public void Reset()
    {
        _bytesPerSecond = 0d;
        _lastBytes = -1;
        _lastSeconds = 0d;
    }

    /// <summary>
    /// Очередная точка: сколько байтов принято к моменту <paramref name="seconds"/>
    /// (одни часы на всю закачку). Счётчик меньше прежнего — началась другая
    /// закачка, отсчёт идёт заново.
    /// </summary>
    public void Sample(long bytes, double seconds)
    {
        if (_lastBytes < 0)
        {
            _lastBytes = bytes;
            _lastSeconds = seconds;
            return;
        }

        if (bytes < _lastBytes)
        {
            _lastBytes = 0;
            _bytesPerSecond = 0d;
        }

        double elapsed = seconds - _lastSeconds;
        if (elapsed <= 0d)
        {
            return;
        }

        double rate = (bytes - _lastBytes) / elapsed;
        _bytesPerSecond = _bytesPerSecond > 0d
            ? RetainedShare * _bytesPerSecond + (1d - RetainedShare) * rate
            : rate;
        _lastBytes = bytes;
        _lastSeconds = seconds;
    }

    /// <summary>Секунды по Stopwatch — монотонные, подходят для точек.</summary>
    public static double NowSeconds => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
