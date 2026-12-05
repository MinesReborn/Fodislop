#nullable enable

using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.AssetPipeline.Loading;
using Kern.Core;
using Kern.Core.Interfaces;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

using Kern.UI.Controls;
using Kern.UI.ServerWindows;

namespace Kern.Tests.UI;

/// <summary>
/// Прогрев конвейера серверных окон. Дерево прогрева захардкожено, а Start
/// переживает сбой записью в журнал — без теста молчащее расхождение дерева
/// с билдерами лишило бы прогрев смысла, и первое окно снова собиралось бы секунды.
/// Прогрев обязан собирать все типы компонентов, вычислять шаблон биндинга
/// и не планировать загрузок: URI картинок пустые по договорённости.
/// </summary>
[TestFixture]
public class PacketUIWarmupTests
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
            throw new NotSupportedException("Warmup must not load animated sprites.");
    }

    // Прогрев не должен планировать ни одной операции: все URI картинок в
    // дереве пустые. Бросок здесь ловит случайное появление настоящего URI.
    private sealed class NoLoadsOperations : IAsyncOperationSupervisor
    {
        public int ActiveCount => 0;

        public void Run(string operationName, Func<CancellationToken, UniTask> operation) =>
            throw new InvalidOperationException($"Warmup scheduled an operation: {operationName}");

        public UniTask StopAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
    }

    private sealed class NullWebLoader : IWebAssetLoader
    {
        public UniTask<Texture2D?> GetTextureAsync(string url, CancellationToken cancellationToken = default) =>
            UniTask.FromResult<Texture2D?>(null);
    }

    [Test]
    public void Warmup_BuildsEveryComponentType_AndComputesBindingTemplate()
    {
        var warmup = new PacketUIWarmup(
            new NullAssetLoader(), new NoLoadsOperations(), new NullWebLoader());

        VisualElement element = warmup.Warmup();

        Assert.That(element.Q<ScrollView>(), Is.Not.Null, "ScrollViewer");
        Assert.That(element.Q<Slider>(), Is.Not.Null, "Slider");
        Assert.That(element.Q<DropdownField>(), Is.Not.Null, "Dropdown");
        Assert.That(element.Q<RegexTextField>(), Is.Not.Null, "TextBox");
        Assert.That(element.Q<Selectable>(), Is.Not.Null, "Selectable");
        Assert.That(element.Q<Button>(), Is.Not.Null, "Кликабельный текст");
        Assert.That(element.Q<UILine>(), Is.Not.Null, "Line");
        Label? computed = element.Query<Label>().ToList()
            .FirstOrDefault(label => label.text == "Прогрев биндинга: 4");
        Assert.That(computed, Is.Not.Null, "{:calc} должен быть вычислен биндингом");
    }
}
