#nullable enable

using System;
using Kern.UI.Chat;
using NUnit.Framework;

namespace Kern.Tests.UI;

public sealed class ChatTimestampTests
{
    // 2026-11-29T01:36:00Z — часы клиента
    private static readonly DateTimeOffset s_now = new(2026, 11, 29, 1, 36, 0, TimeSpan.Zero);

    // 2026-01-01T00:00:00Z. Единицу определяет только порядок величины значения,
    // поэтому одна и та же отметка в секундах и в миллисекундах сводится к миллисекундам
    [TestCase(1_767_225_600L)]
    [TestCase(1_767_225_600_000L)]
    public void ToUnixMilliseconds_ScalesSecondsAndKeepsMilliseconds(long timestamp)
    {
        Assert.That(ChatTimestamp.ToUnixMilliseconds(timestamp), Is.EqualTo(1_767_225_600_000L));
    }

    // 0 — «вечно», отрицательное — «не мут»: признаки масштабировать нельзя
    [TestCase(0L)]
    [TestCase(-1L)]
    public void ToUnixMilliseconds_KeepsSignValues(long timestamp)
    {
        Assert.That(ChatTimestamp.ToUnixMilliseconds(timestamp), Is.EqualTo(timestamp));
    }

    // И секунды, и миллисекунды читаются в одно и то же местное время
    [TestCase(1_767_225_600L)]
    [TestCase(1_767_225_600_000L)]
    public void TryToLocal_ReadsSecondsAndMilliseconds(long timestamp)
    {
        Assert.That(ChatTimestamp.TryToLocal(timestamp, s_now, out DateTimeOffset local), Is.True);
        Assert.That(local.ToUnixTimeMilliseconds(), Is.EqualTo(1_767_225_600_000L));
    }

    // 0 — «время не записано», отрицательное — «не мут»
    [TestCase(0L)]
    [TestCase(-1L)]
    public void TryToLocal_RejectsSignValues(long timestamp)
    {
        Assert.That(ChatTimestamp.TryToLocal(timestamp, s_now, out _), Is.False);
    }

    // Значение живого сервера: в секундах это 2003 год, раньше появления игры.
    // Время из него не выдумывается
    [Test]
    public void TryToLocal_RejectsTimeBeforeTheGameExisted()
    {
        Assert.That(ChatTimestamp.TryToLocal(1_065_513_224L, s_now, out _), Is.False);
    }

    // Часы сервера и клиента могут расходиться, но не на сутки: всё, что дальше,
    // — чужие часы, а не время сообщения
    [Test]
    public void TryToLocal_RejectsTimeBeyondADayAhead()
    {
        long withinADay = s_now.AddHours(23).ToUnixTimeSeconds();
        long beyondADay = s_now.AddHours(25).ToUnixTimeSeconds();

        Assert.That(ChatTimestamp.TryToLocal(withinADay, s_now, out _), Is.True);
        Assert.That(ChatTimestamp.TryToLocal(beyondADay, s_now, out _), Is.False);
    }

    [Test]
    public void TryToLocal_RejectsValueOutsideDateTimeOffset()
    {
        Assert.That(ChatTimestamp.TryToLocal(long.MaxValue, s_now, out _), Is.False);
    }
}
