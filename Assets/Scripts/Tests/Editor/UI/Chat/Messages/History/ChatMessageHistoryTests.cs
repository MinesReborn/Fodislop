#nullable enable

using Kern.UI.Chat;
using MinesServer.Networking.Server.Packets.Chat;
using NUnit.Framework;
using Color = System.Drawing.Color;

namespace Kern.Tests.UI;

public sealed class ChatMessageHistoryTests
{
    private static ChatMessagePacket MakeMessage(long id, string text = "привет", long timestamp = 1000) =>
        new(id, timestamp, 7, 0, Color.White, "Шахтёр", Color.Yellow, text);

    [Test]
    public void TryAdd_RejectsRepeatedMessage()
    {
        var history = new ChatMessageHistory();

        Assert.That(history.TryAdd(MakeMessage(1), "строка", "10:00"), Is.True);
        Assert.That(history.TryAdd(MakeMessage(1), "строка", "10:00"), Is.False);

        Assert.That(history.GetMessages(), Has.Count.EqualTo(1));
    }

    // Живая рассылка и страница истории остаются одной строкой, даже если поля
    // записи между доставкой и хранением разошлись: сообщение с Id — это его Id.
    [Test]
    public void TryAdd_MatchesByIdWhenOtherFieldsDiffer()
    {
        var history = new ChatMessageHistory();

        Assert.That(history.TryAdd(MakeMessage(5), "строка"), Is.True);
        Assert.That(
            history.TryAdd(new ChatMessagePacket(5, 9000, 9, 2, Color.Red, "Другой", Color.Red, "иначе"), "строка"),
            Is.False);

        Assert.That(history.GetMessages(), Has.Count.EqualTo(1));
    }

    // Нулевой Id у разных строк ничего общего не означает: без Id различает только содержимое
    [Test]
    public void TryAdd_KeepsDistinctMessagesWithoutId()
    {
        var history = new ChatMessageHistory();

        Assert.That(history.TryAdd(MakeMessage(0, "первое"), "строка"), Is.True);
        Assert.That(history.TryAdd(MakeMessage(0, "второе"), "строка"), Is.True);

        Assert.That(history.GetMessages(), Has.Count.EqualTo(2));
    }

    [Test]
    public void TryAdd_RejectsRepeatedMessageWithoutId()
    {
        var history = new ChatMessageHistory();
        ChatMessagePacket message = MakeMessage(0);

        Assert.That(history.TryAdd(message, "строка"), Is.True);
        Assert.That(history.TryAdd(message, "строка"), Is.False);

        Assert.That(history.GetMessages(), Has.Count.EqualTo(1));
    }

    // Страница истории шире ленты: строки, ушедшие из неё, повторно не добавляются
    [Test]
    public void TryAdd_RemembersMessagesTrimmedFromFeed()
    {
        var history = new ChatMessageHistory();
        for (long id = 1; id <= ChatMessageHistory.MaxMessages + 5; id++)
        {
            Assert.That(history.TryAdd(MakeMessage(id), "строка"), Is.True);
        }

        Assert.That(history.GetMessages(), Has.Count.EqualTo(ChatMessageHistory.MaxMessages));
        Assert.That(history.TryAdd(MakeMessage(1), "строка"), Is.False);
        Assert.That(history.GetMessages(), Has.Count.EqualTo(ChatMessageHistory.MaxMessages));
    }

    [Test]
    public void TryAdd_ForgetsOldestBeyondRememberedLimit()
    {
        var history = new ChatMessageHistory();
        for (long id = 1; id <= ChatMessageHistory.MaxRememberedMessages + 1; id++)
        {
            history.TryAdd(MakeMessage(id), "строка");
        }

        Assert.That(history.TryAdd(MakeMessage(1), "строка"), Is.True);
        Assert.That(history.TryAdd(MakeMessage(ChatMessageHistory.MaxRememberedMessages + 1), "строка"), Is.False);
    }

    [Test]
    public void Clear_ForgetsMessages()
    {
        var history = new ChatMessageHistory();
        history.TryAdd(MakeMessage(1), "строка");

        history.Clear();

        Assert.That(history.GetMessages(), Is.Empty);
        Assert.That(history.TryAdd(MakeMessage(1), "строка"), Is.True);
    }

    [Test]
    public void TryAdd_KeepsMessageIdAndTime()
    {
        var history = new ChatMessageHistory();

        history.TryAdd(MakeMessage(42, timestamp: 5000), "текст", "13:07");

        var (formatted, messageId, time) = history.GetMessages()[0];
        Assert.That(formatted, Is.EqualTo("текст"));
        Assert.That(messageId, Is.EqualTo(42));
        Assert.That(time, Is.EqualTo("13:07"));
    }
}
