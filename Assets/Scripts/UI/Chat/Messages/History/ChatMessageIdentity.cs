#nullable enable

using System;
using MinesServer.Networking.Server.Packets.Chat;

namespace Kern.UI.Chat;

// Одно и то же сообщение сервера может прийти дважды: живой рассылкой и
// затем в странице заново запрошенной истории; для ленты это одна строка.
// Сообщение с Id — это его Id (по нему сервер резолвит отправителя при клике
// на строку), без Id — только полное совпадение полей: нулевой Id у разных
// строк ничего общего не означает.
internal readonly struct ChatMessageIdentity : IEquatable<ChatMessageIdentity>
{
    private readonly ChatMessagePacket _message;

    public ChatMessageIdentity(ChatMessagePacket message)
    {
        _message = message;
    }

    public bool Equals(ChatMessageIdentity other) =>
        (_message.Id != 0 && _message.Id == other._message.Id) ||
        _message.Equals(other._message);

    public override int GetHashCode() =>
        _message.Id != 0 ? _message.Id.GetHashCode() : _message.GetHashCode();
}
