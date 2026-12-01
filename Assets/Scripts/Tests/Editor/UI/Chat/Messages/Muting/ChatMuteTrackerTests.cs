#nullable enable

using System;
using Kern.Core.Localization;
using Kern.UI.Chat;
using MinesServer.Networking.Server.Packets.Chat;
using NUnit.Framework;

namespace Kern.Tests.UI;

public sealed class ChatMuteTrackerTests
{
    // Срок мута — та же отметка времени сервера, что и у сообщения: в секундах
    // она как миллисекунды всегда в прошлом, и блокировка не включалась
    [Test]
    public void ApplyMute_SecondsAhead_BlocksUntilEnd()
    {
        var tracker = new ChatMuteTracker();

        tracker.ApplyMute(
            new ChatMutePacket(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600, "спам", 1, "Модератор"),
            new NoLocalization(),
            out _,
            out _);

        Assert.That(tracker.IsMuted, Is.True);
    }

    [Test]
    public void ApplyMute_SecondsPassed_DoesNotBlock()
    {
        var tracker = new ChatMuteTracker();

        tracker.ApplyMute(
            new ChatMutePacket(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600, "спам", 1, "Модератор"),
            new NoLocalization(),
            out _,
            out _);

        Assert.That(tracker.IsMuted, Is.False);
    }

    [Test]
    public void ApplyMute_ZeroEnd_BlocksForever()
    {
        var tracker = new ChatMuteTracker();

        tracker.ApplyMute(
            new ChatMutePacket(0, 0, "спам", 1, "Модератор"),
            new NoLocalization(),
            out _,
            out _);

        Assert.That(tracker.IsMuted, Is.True);
    }

    private sealed class NoLocalization : ILocalizationService
    {
        public string CurrentLanguage => string.Empty;

        public event Action? OnLanguageChanged { add { } remove { } }

        public void RegisterLocalizable(ILocalizableUI target)
        {
        }

        public void UnregisterLocalizable(ILocalizableUI target)
        {
        }

        public void SetLanguage(string languageCode)
        {
        }

        public string Get(string key, params object[] args) => key;

        public bool HasKey(string key) => true;
    }
}
