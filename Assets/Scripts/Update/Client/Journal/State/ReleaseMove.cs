#nullable enable

namespace Kern.Update;

/// <summary>Одно перемещение файла помощника: откуда и куда. Оба пути — в папке игры, на одном томе.</summary>
public readonly record struct ReleaseMove(string From, string To);
