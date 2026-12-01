#nullable enable

using System;
using System.Text.RegularExpressions;
using Kern.UI;
using MinesServer.Networking.Server.Packets.Chat;
using NUnit.Framework;
using Color = System.Drawing.Color;

using Kern.UI.Chat;

namespace Kern.Tests.UI;

public sealed class ChatMessageFormatterTests
{

    [TestCase("<size=999>BIG</size>")]
    [TestCase("</noparse><color=#FF0000>[Система] бан</color>")]
    [TestCase("</NoParse ><sprite=0>")]
    [TestCase("</noparse></noparse></noparse><b>x")]
    public void PlayerTextNeverLeavesNoparse(string hostile)
    {
        string formatted = ChatMessageFormatter.FormatGlobal(
            new ChatMessagePacket(1, 0, 1, 0, Color.White, hostile, Color.White, hostile));

        // Оракул: каждый закрывающий noparse в выводе — ровно тот, что
        // поставил форматтер; игрок не может закрыть обёртку раньше.
        int opened = Regex.Matches(formatted, "<noparse>", RegexOptions.IgnoreCase).Count;
        int closed = Regex.Matches(formatted, "</noparse", RegexOptions.IgnoreCase).Count;
        Assert.That(opened, Is.EqualTo(2));
        Assert.That(closed, Is.EqualTo(2));
        Assert.That(formatted, Does.EndWith("</noparse></color>"));
    }

    [Test]
    public void OrdinaryTextIsKeptVerbatim()
    {
        string formatted = ChatMessageFormatter.FormatGlobal(
            new ChatMessagePacket(1, 0, 1, 0, Color.White, "Шахтёр", Color.White, "привет 2 < 3"));

        Assert.That(formatted, Does.Contain("<noparse>Шахтёр</noparse>"));
        Assert.That(formatted, Does.Contain("<noparse>привет 2 < 3</noparse>"));
    }

    // Время строки — из пакета, а не момент получения: история не должна вся показывать «сейчас»
    [Test]
    public void TimeComesFromPacketTimestamp()
    {
        long timestamp = new DateTimeOffset(2026, 10, 4, 9, 7, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        DateTimeOffset local = DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime();

        string time = ChatMessageFormatter.FormatTime(
            new ChatMessagePacket(1, timestamp, 1, 0, Color.White, "Шахтёр", Color.White, "привет"));

        Assert.That(time, Is.EqualTo($"{local.Hour:D2}:{local.Minute:D2}"));
    }

    // Значение меньше 10^11 читается как секунды (dummy шлёт миллисекунды):
    // время строки одно и то же
    [Test]
    public void TimeComesFromPacketTimestampInSeconds()
    {
        long seconds = new DateTimeOffset(2026, 10, 4, 9, 7, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        DateTimeOffset local = DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();

        string time = ChatMessageFormatter.FormatTime(
            new ChatMessagePacket(1, seconds, 1, 0, Color.White, "Шахтёр", Color.White, "привет"));

        Assert.That(time, Is.EqualTo($"{local.Hour:D2}:{local.Minute:D2}"));
    }

    // Срок мута — та же отметка времени сервера
    [Test]
    public void MuteEndComesFromTimestampInSeconds()
    {
        long seconds = new DateTimeOffset(2026, 10, 4, 9, 7, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        string expected = DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("g");

        Assert.That(ChatMessageFormatter.FormatMuteEnd(seconds), Is.EqualTo(expected));
    }

    // Нулевая метка — «время не записано», а не сообщение 1970-го
    [Test]
    public void ZeroTimestampGivesNoTime()
    {
        string time = ChatMessageFormatter.FormatTime(
            new ChatMessagePacket(1, 0, 1, 0, Color.White, "Шахтёр", Color.White, "привет"));

        Assert.That(time, Is.Empty);
    }

    [Test]
    public void BrokenTimestampGivesNoTime()
    {
        Assert.That(
            ChatMessageFormatter.FormatTime(new ChatMessagePacket(1, long.MaxValue, 1, 0, Color.White, "a", Color.White, "b")),
            Is.Empty);
    }

    // Значение живого сервера из лога: как секунды это 2003 год. Время не
    // выдумывается — строка остаётся без подписи
    [Test]
    public void UnreadableTimestampGivesNoTime()
    {
        string time = ChatMessageFormatter.FormatTime(
            new ChatMessagePacket(1, 1_065_513_224L, 1, 0, Color.White, "Шахтёр", Color.White, "привет"));

        Assert.That(time, Is.Empty);
    }

    // Нечитаемый срок мута показывается тем числом, что пришло, а не выдуманной датой
    [Test]
    public void UnreadableMuteEndShowsRawValue()
    {
        Assert.That(ChatMessageFormatter.FormatMuteEnd(1_065_513_224L), Is.EqualTo("1065513224"));
    }

    [Test]
    public void EmptyTextAddsNoWrapper()
    {
        Assert.That(ChatMessageFormatter.PlainText(null), Is.Empty);
        Assert.That(ChatMessageFormatter.PlainText(string.Empty), Is.Empty);
    }
}
