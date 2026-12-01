#nullable enable

using System;

namespace Kern.UI.Chat;

// Отметки времени в пакетах чата (Timestamp сообщения, EndsAt мута). Единица
// в протоколе не записана: dummy-сервер ставит Unix-миллисекунды. Секунды и
// миллисекунды различаются порядком величины, поэтому значение сводится к
// миллисекундам по величине — но прочитанное время идёт в дело, только если
// оно возможно. Живой сервер присылает значения, которые в Unix-время не
// складываются (1065513224 — это 2003 год): выдумывать из них время нельзя,
// строка остаётся без подписи. Ноль и отрицательные значения — не время,
// а признаки «вечно» и «не мут»: проходят как есть.
internal static class ChatTimestamp
{
    // 10^11 секунд — год 5138, 10^11 миллисекунд — 1973-й: по одну сторону порога
    // реальная дата возможна только в одной единице
    private const long UnixSecondsUpperBound = 100_000_000_000;

    // 2010-01-01T00:00:00Z: сообщение в чате не могло быть отправлено раньше игры
    private const long EarliestPossibleMilliseconds = 1_262_304_000_000L;

    private static readonly TimeSpan s_futureTolerance = TimeSpan.FromHours(24);

    public static long ToUnixMilliseconds(long timestamp)
    {
        if (timestamp <= 0 || timestamp >= UnixSecondsUpperBound)
        {
            return timestamp;
        }

        return timestamp * 1000;
    }

    // Время в местном поясе; false — значение временем не читается: признак
    // «нет времени», дата вне DateTimeOffset, раньше игры или дальше суток
    // от часов клиента (большее расхождение — чужие часы, а не время сообщения)
    public static bool TryToLocal(long timestamp, DateTimeOffset now, out DateTimeOffset local)
    {
        local = default;
        long milliseconds = ToUnixMilliseconds(timestamp);
        if (milliseconds < EarliestPossibleMilliseconds)
        {
            return false;
        }

        try
        {
            local = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        return local <= now + s_futureTolerance;
    }
}
