#nullable enable

using System.Collections.Generic;
using MinesServer.Data;

namespace Kern.Game.Inventory;

/// <summary>
/// Зеркало Placement-блоков items.json сервера (NewMinesServer/MinesServer/items.json,
/// состояние на 2026-11-30): строки сетки футпринта, якорь внутри сетки и
/// дистанция якоря от игрока для всех 18 устанавливаемых предметов.
/// Символы строк — конвенция ItemsSerializer: W = стена, D = дверь,
/// C = угол, R = дорога пака, Y = золотая дорога, G = ворота,
/// E = очищенная клетка, «.» = вне пака. Строка 0 — верхняя (серверная Y
/// растёт вниз).
/// Нужно там, где протокол не передаёт позицию якоря внутри сетки:
/// клеточный фолбэк голограммы и ответы dummy-сервера. При изменении
/// items.json — обновить зеркально.
/// </summary>
public static class ServerPlacementCatalog
{
    public readonly record struct Entry(
        int AnchorX,
        int AnchorY,
        int AnchorDistance,
        string[] Rows);

    private static readonly Dictionary<ItemType, Entry> s_entries = new()
    {
        [ItemType.Teleport] = new(1, 1, 2, ["WWW", "WDW", "WDW", "RRR", "RRR", "RRR"]),
        [ItemType.Resp] = new(1, 1, 2, ["WWWRRRR", "WDDRRRR", "WWWRRRR", "WDWRRRR", ".R.....", ".R....."]),
        [ItemType.Up] = new(1, 2, 3, ["CWC", "WWW", "WDW", "WDW", ".R.", ".R."]),
        [ItemType.Market] = new(4, 4, 2,
        [
            "....R....",
            "....R....",
            "..CWDWC..",
            "..WWDWW..",
            "RRDDDDDRR",
            "..WWDWW..",
            "..CWDWC..",
            "....R....",
            "....R....",
        ]),
        [ItemType.Clans] = new(2, 1, 3, ["CWWWC", "WWDWW", "WWDWW", "CWRWC", "..R..", "..R.."]),
        [ItemType.Craft] = new(1, 1, 2, ["CWC", "WDW", "WDW", ".R.", ".R."]),
        [ItemType.BombShop] = new(2, 1, 2, ["CWWWC", "WWDWW", "CWDWC", "..R..", "..R.."]),
        [ItemType.Gun] = new(2, 2, 2, ["..R..", ".WRW.", "RRRRR", ".WRW.", "..R.."]),
        [ItemType.Gate] = new(0, 0, 1, ["G"]),
        [ItemType.Storage] = new(1, 1, 2, ["WWW", "WDW", ".R.", ".R."]),
        [ItemType.ScienceCentre] = new(4, 1, 6,
        [
            "..WWWWW..",
            ".WWWDWWW.",
            "WWWDWWWWW",
            "WWWRRRWWW",
            "WWWRRRWWW",
            "...RRR...",
        ]),
        [ItemType.Jobs] = new(2, 1, 3, ["CWWWW", "WWDWW", "WWDWW", "..R..", "..R.."]),
        [ItemType.Levi] = new(0, 0, 1, ["E"]),
        [ItemType.Sign] = new(0, 0, 2, ["E"]),
        [ItemType.Observatory] = new(1, 1, 2, ["WWW", "WDW", "WDW", ".R.", ".R."]),
        [ItemType.Mayak] = new(2, 2, 2, ["CWWWC", "WWWWW", "WWDWW", "WWDWW", "CWDWC", "..R..", "..R.."]),
        [ItemType.NPC] = new(0, 0, 2, ["Y"]),
        [ItemType.CreditPack] = new(2, 2, 1, [".YYY.", "YCWCY", "YWDWY", "YCWCY", ".YYY."]),
    };

    public static bool TryGet(ItemType item, out Entry entry)
    {
        return s_entries.TryGetValue(item, out entry);
    }
}
