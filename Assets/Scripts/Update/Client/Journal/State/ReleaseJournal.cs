#nullable enable

using System.Collections.Generic;
using Newtonsoft.Json;

namespace Kern.Update;

/// <summary>
/// Журнал применения релиза: что заменяется в папке игры и дошло ли дело до
/// конца. Пишется до запуска помощника. «applying» — применение не доведено,
/// его продолжает следующий запуск; «applied» — файлы заменены, резервы
/// (`.old`) ждут, пока новая версия не докажет, что запускается;
/// «rolling-back» — новая версия не запустилась, резерв возвращается на место.
/// </summary>
public sealed class ReleaseJournal
{
    public const string FileName = "journal.json";

    public const string ApplyingPhase = "applying";

    public const string AppliedPhase = "applied";

    public const string RollingBackPhase = "rolling-back";

    public int Version { get; set; }

    public string Phase { get; set; } = ApplyingPhase;

    /// <summary>Сколько запусков подряд новая версия не дожила до подтверждения.</summary>
    public int Attempts { get; set; }

    /// <summary>
    /// Прежний сеанс не завершился через обычный выход: после старта поле
    /// поднимается, при выходе снимается. Поднятое при следующем старте — признак сбоя.
    /// </summary>
    public bool Running { get; set; }

    /// <summary>Сколько раз помощник уже пытался перенести файлы этой фазы.</summary>
    public int HelperRuns { get; set; }

    public List<ReleaseStep> Steps { get; set; } = new();
}
