#nullable enable

using System.Collections.Generic;
using MinesServer.Networking.Server.Packets.Chat;

namespace Kern.UI.Chat;

internal sealed class ChatMessageHistory
{
    public const int MaxMessages = 20;

    // История приходит страницей целиком, а не только новыми строками, поэтому
    // помнятся и сообщения, уже ушедшие из ленты: иначе повторный запрос снова
    // поставил бы их в конец. Запас больше любой страницы — счётчик сообщений
    // в пакете занимает один байт.
    public const int MaxRememberedMessages = 1024;

    private readonly List<(string Formatted, long MessageId, string Time)> _messages = new();
    private readonly HashSet<ChatMessageIdentity> _rememberedMessages = new();
    private readonly Queue<ChatMessageIdentity> _rememberedOrder = new();

    // MessageId — идентификатор сообщения (ChatMessagePacket.Id, 0 = системная
    // строка без клика); из него сервер резолвит отправителя при клике (Cpri).
    // Time — «18:42» для строки игрока, пусто у системной строки
    public void Add(string formattedMessage, long messageId = 0, string time = "")
    {
        _messages.Add((formattedMessage, messageId, time));
        while (_messages.Count > MaxMessages)
        {
            _messages.RemoveAt(0);
        }
    }

    // false — сообщение уже показано: повтор в заново запрошенной истории или
    // дубль живой рассылки
    public bool TryAdd(ChatMessagePacket message, string formattedMessage, string time = "")
    {
        var identity = new ChatMessageIdentity(message);
        if (!_rememberedMessages.Add(identity))
        {
            return false;
        }

        _rememberedOrder.Enqueue(identity);
        while (_rememberedOrder.Count > MaxRememberedMessages)
        {
            _rememberedMessages.Remove(_rememberedOrder.Dequeue());
        }

        Add(formattedMessage, message.Id, time);
        return true;
    }

    public void Clear()
    {
        _messages.Clear();
        _rememberedMessages.Clear();
        _rememberedOrder.Clear();
    }

    public IReadOnlyList<(string Formatted, long MessageId, string Time)> GetMessages() => _messages;
}
