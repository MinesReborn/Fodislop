#nullable enable

namespace Kern.Core;

public static class ChatProtocolLimits
{
    public const int MaximumGlobalChatLength = 256;
    public const int MaximumLocalChatLength = 256;

    // Дефолтного тега канала у клиента нет: канал по умолчанию — первая
    // запись ChatListPacket (сервер кладёт её первой, GlobalChat.Ordered),
    // выбор делает GlobalChatChannelPresenter.ApplyChatList.
}
