#nullable enable

namespace Kern.Core;

/// <summary>
/// Палитра цвета сообщений в чате: зеркальная таблица серверной
/// (<c>ProtocolChat.ChatColor</c>, легаси-индексы <c>Account.ChatColor</c>).
/// Пикер окна чата показывает свотчи и шлёт <c>ChangeChatColorPacket</c> с
/// ARGB — сервер маппит его в ближайший индекс (для всех 12 совпадение
/// точное) и красит выбранным цветом и ник, и текст сообщений.
/// Отображение свотчей — классы .chat-color--cN в Chat.uss; литералы USS
/// из кода не читаются, правка палитры — в обоих местах (как у MapPlaceColors).
/// </summary>
public static class ChatColorPalette
{
    /// <summary>Кэш-значение «цвет ещё не выбирали» (InterfaceSettings.ChatColor).</summary>
    public const int NotChosen = -1;

    public readonly record struct Entry(int Code, int Argb, string NameKey);

    public static readonly Entry[] Entries =
    [
        // ARGB как int (ToArgb): alpha FF → старший бит → отрицательное значение
        new(0, unchecked((int)0xFFFFB2B2), "chat.color.0"),
        new(2, unchecked((int)0xFFFFE0B2), "chat.color.2"),
        new(5, unchecked((int)0xFFBADB9A), "chat.color.5"),
        new(7, unchecked((int)0xFF9ADBA0), "chat.color.7"),
        new(8, unchecked((int)0xFFB2FFD1), "chat.color.8"),
        new(9, unchecked((int)0xFF9ADBC8), "chat.color.9"),
        new(10, unchecked((int)0xFFB2FFFF), "chat.color.10"),
        new(11, unchecked((int)0xFF9AC8DB), "chat.color.11"),
        new(12, unchecked((int)0xFFB2D1FF), "chat.color.12"),
        new(14, unchecked((int)0xFFC2B2FF), "chat.color.14"),
        new(16, unchecked((int)0xFFF0B2FF), "chat.color.16"),
        new(18, unchecked((int)0xFFFFB2E0), "chat.color.18"),
    ];
}
