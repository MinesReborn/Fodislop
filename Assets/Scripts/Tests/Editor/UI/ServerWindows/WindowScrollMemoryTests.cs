#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Networking.Processing;
using Kern.UI.ServerWindows;
using MinesServer.Networking.Server.Packets.GUI;
using MinesServer.Networking.Server.Packets.GUI.Components;
using MinesServer.Networking.Server.Packets.GUI.Components.Containers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

using Kern.AssetPipeline.Loading;

namespace Kern.Tests.UI;

/// <summary>
/// Прокрутка скроллеров переживает перерисовку окна: сервер рисует окно заново
/// на каждое действие, и новый рендер получает положения скроллеров прежнего —
/// только того же окна, только по открытым осям; названный сервером скроллер
/// узнаётся по имени, прочие — по порядку в окне.
/// </summary>
[TestFixture]
public class WindowScrollMemoryTests
{
    private sealed class NullAssetLoader : IAssetLoader
    {
        public int PendingAssetCount => 0;

        public int QueuedAssetCount => 0;

        public bool IsKnownMissing(string filename) => false;

        public event System.Action<System.Collections.Generic.IReadOnlyCollection<string>>? AssetsChanged
        {
            add { }
            remove { }
        }

        public void ReplaceAssets(System.Collections.Generic.IReadOnlyCollection<string> filenames) { }

        public UniTask<byte[]?> GetAssetBytesAsync(
            string filename,
            CancellationToken cancellationToken = default) =>
            UniTask.FromResult<byte[]?>(null);

        public UniTask<byte[]?> GetAssetBytesAsync(
            string filename,
            string expectedETag,
            CancellationToken cancellationToken = default) =>
            UniTask.FromResult<byte[]?>(null);

        public UniTask<string> GetAssetPathAsync(
            string filename,
            CancellationToken cancellationToken = default) =>
            UniTask.FromResult(string.Empty);

        public UniTask<Texture2D?> GetTextureAsync(
            string filename,
            CancellationToken cancellationToken = default) =>
            UniTask.FromResult<Texture2D?>(null);

        public UniTask<AnimatedSpriteData> GetAnimatedSpritesAsync(
            string filename,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Scroll memory must not load animated sprites.");
    }

    private sealed class NoOpOperations : IAsyncOperationSupervisor
    {
        public int ActiveCount => 0;

        public void Run(string operationName, Func<CancellationToken, UniTask> operation)
        {
        }

        public UniTask StopAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
    }

    private sealed class NullWebLoader : IWebAssetLoader
    {
        public UniTask<Texture2D?> GetTextureAsync(string url, CancellationToken cancellationToken = default) =>
            UniTask.FromResult<Texture2D?>(null);
    }

    private static VisualElement Window(params IGUIComponentPacket[] content) =>
        new PacketUIBuilder(new NullAssetLoader(), new NoOpOperations(), new NullWebLoader())
            .Build(PacketTestFactory.DockPanel(content));

    private static ScrollViewerPacket Scroller(
        ScrollbarVisibility horizontal,
        ScrollbarVisibility vertical,
        string name,
        params IGUIComponentPacket[] children) =>
        PacketTestFactory.Scroll(horizontal, vertical, name, children);

    // Лента («прокрутка только вбок»): вертикаль погашена.
    private static ScrollViewerPacket Strip(string card) =>
        Scroller(ScrollbarVisibility.Auto, ScrollbarVisibility.Hidden, string.Empty, PacketTestFactory.Text(card, ""));

    // Тело вкладки: прокрутка вниз, горизонталь погашена.
    private static ScrollViewerPacket Body(string line) =>
        Scroller(ScrollbarVisibility.Hidden, ScrollbarVisibility.Auto, string.Empty, PacketTestFactory.Text(line, ""));

    // То же тело, названное сервером.
    private static ScrollViewerPacket NamedBody(string name) =>
        Scroller(ScrollbarVisibility.Hidden, ScrollbarVisibility.Auto, name, PacketTestFactory.Text("заряд", ""));

    private static List<ScrollView> ScrollViewers(VisualElement window) => window.Query<ScrollView>().ToList();

    [Test]
    public void Redraw_OfSameWindow_KeepsScrollOffsets()
    {
        VisualElement previous = Window(Strip("НАДЕТЬ"), Body("заряд"));
        ScrollViewers(previous)[0].scrollOffset = new Vector2(284f, 0f);
        ScrollViewers(previous)[1].scrollOffset = new Vector2(0f, 600f);

        WindowScrollMemory memory = WindowScrollMemory.Capture("w12resp", previous);
        VisualElement next = Window(Strip("НАДЕТО"), Body("заряд"));
        memory.Restore("w13resp", next);

        Assert.That(ScrollViewers(next)[0].scrollOffset, Is.EqualTo(new Vector2(284f, 0f)));
        Assert.That(ScrollViewers(next)[1].scrollOffset, Is.EqualTo(new Vector2(0f, 600f)));
    }

    [Test]
    public void Window_OfAnotherKind_StartsFromTop()
    {
        VisualElement list = Window(Body("строение"));
        ScrollViewers(list)[0].scrollOffset = new Vector2(0f, 600f);

        WindowScrollMemory memory = WindowScrollMemory.Capture("w12blds", list);
        VisualElement detail = Window(Body("параметры"));
        memory.Restore("w13gun", detail);

        Assert.That(ScrollViewers(detail)[0].scrollOffset, Is.EqualTo(Vector2.zero));
    }

    [Test]
    public void Axis_ClosedInEitherRender_IsNotCarried()
    {
        VisualElement strip = Window(Strip("НАДЕТЬ"));
        ScrollViewers(strip)[0].scrollOffset = new Vector2(284f, 90f);
        VisualElement body = Window(Body("заряд"));
        ScrollViewers(body)[0].scrollOffset = new Vector2(40f, 600f);

        VisualElement nextBody = Window(Body("заряд"));
        WindowScrollMemory.Capture("w12resp", strip).Restore("w13resp", nextBody);
        VisualElement nextStrip = Window(Strip("НАДЕТЬ"));
        WindowScrollMemory.Capture("w13resp", body).Restore("w14resp", nextStrip);

        Assert.That(ScrollViewers(nextBody)[0].scrollOffset, Is.EqualTo(Vector2.zero),
            "лента не отдаёт телу вкладки положение по закрытой оси");
        Assert.That(ScrollViewers(nextStrip)[0].scrollOffset, Is.EqualTo(Vector2.zero),
            "тело вкладки не отдаёт ленте положение по закрытой оси");
    }

    [Test]
    public void Scroller_AbsentFromPreviousRender_StartsFromTop()
    {
        VisualElement strip = Window(Strip("НАДЕТЬ"));
        ScrollViewers(strip)[0].scrollOffset = new Vector2(284f, 0f);

        VisualElement tab = Window(Strip("НАДЕТЬ"), Body("заряд"));
        WindowScrollMemory.Capture("w12resp", strip).Restore("w13resp", tab);

        Assert.That(ScrollViewers(tab)[1].scrollOffset, Is.EqualTo(Vector2.zero));
    }

    [Test]
    public void NamedScroller_IsFoundByName_WhereverItStands()
    {
        // Тело вкладки сервер называет по вкладке и глубине подвида.
        VisualElement list = Window(
            NamedBody("tab:1:0"),
            Scroller(ScrollbarVisibility.Auto, ScrollbarVisibility.Auto, string.Empty, PacketTestFactory.Text("подсказка", "")));
        ScrollViewers(list)[0].scrollOffset = new Vector2(0f, 600f);

        // В следующем рендере перед телом появился ещё один скроллер: по порядку
        // прокрутка досталась бы чужому, по имени остаётся своим.
        ScrollViewerPacket hint = Scroller(
            ScrollbarVisibility.Auto, ScrollbarVisibility.Auto, string.Empty, PacketTestFactory.Text("подсказка", ""));
        VisualElement next = Window(hint, NamedBody("tab:1:0"));
        WindowScrollMemory.Capture("w12resp", list).Restore("w13resp", next);

        Assert.That(ScrollViewers(next)[0].scrollOffset, Is.EqualTo(Vector2.zero), "прокрутка ушла чужому скроллеру");
        Assert.That(ScrollViewers(next)[1].scrollOffset, Is.EqualTo(new Vector2(0f, 600f)), "именованный скроллер не получил прокрутку");
    }

    [Test]
    public void NamedScroller_OfAnotherTab_StartsFromTop()
    {
        // Соседняя вкладка называет своё тело иначе: прокрутка не переходит ей,
        // хотя скроллер стоит на том же месте в окне.
        VisualElement settings = Window(NamedBody("tab:3:0"));
        ScrollViewers(settings)[0].scrollOffset = new Vector2(0f, 600f);

        VisualElement fed = Window(NamedBody("tab:2:0"));
        WindowScrollMemory.Capture("w12resp", settings).Restore("w13resp", fed);

        Assert.That(ScrollViewers(fed)[0].scrollOffset, Is.EqualTo(Vector2.zero));
    }

    [Test]
    public void Tag_WithoutWindowHint_NeverMatches()
    {
        VisualElement body = Window(Body("заряд"));
        ScrollViewers(body)[0].scrollOffset = new Vector2(0f, 600f);

        VisualElement next = Window(Body("заряд"));
        WindowScrollMemory.Capture("w12", body).Restore("w13", next);

        Assert.That(ScrollViewers(next)[0].scrollOffset, Is.EqualTo(Vector2.zero));
    }

    [Test]
    public void SameTag_WithoutCounter_Matches()
    {
        // Офлайн-заглушка сервера выдаёт тегом сам хинт окна, без счётчика.
        VisualElement body = Window(Body("заряд"));
        ScrollViewers(body)[0].scrollOffset = new Vector2(0f, 600f);

        VisualElement next = Window(Body("заряд"));
        WindowScrollMemory.Capture("clan_list", body).Restore("clan_list", next);

        Assert.That(ScrollViewers(next)[0].scrollOffset, Is.EqualTo(new Vector2(0f, 600f)));
    }
}
