#nullable enable

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.AssetPipeline.Cache;
using NUnit.Framework;

namespace Kern.Tests.AssetPipeline;

/// <summary>
/// Контракт общей загрузки файла: загрузка принадлежит кэшу, а не тому, кто её запросил.
/// </summary>
[TestFixture]
public sealed class AssetCacheTests
{
    private const string Filename = "Visual/Skin/Standard.png";

    // Сразу запускает операцию с токеном, который настоящий supervisor дал бы ей сам.
    private sealed class ImmediateSupervisor : IAsyncOperationSupervisor
    {
        private readonly CancellationToken _lifetime;

        public ImmediateSupervisor(CancellationToken lifetime)
        {
            _lifetime = lifetime;
        }

        public int ActiveCount => 0;

        public void Run(string operationName, Func<CancellationToken, UniTask> operation) =>
            operation(_lifetime).Forget();

        public UniTask StopAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
    }

    [Test]
    public void CancelledWaiter_LeavesTheLoadRunning_AndTheFileIsCached()
    {
        var load = new UniTaskCompletionSource<byte[]?>();
        byte[] expected = [1, 2, 3];
        var cache = new AssetCache(
            (_, _) => load.Task,
            () => new ImmediateSupervisor(CancellationToken.None));
        using CancellationTokenSource waiter = new();

        UniTask<byte[]?> waiting = cache.GetBytesAsync(Filename, waiter.Token);
        waiter.Cancel();
        load.TrySetResult(expected);

        Assert.That(() => waiting.GetAwaiter().GetResult(), Throws.InstanceOf<OperationCanceledException>());
        UniTask<byte[]?> later = cache.GetBytesAsync(Filename);
        Assert.That(later.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        Assert.That(later.GetAwaiter().GetResult(), Is.EqualTo(expected));
    }

    [Test]
    public void LoadRuns_UnderSupervisorToken_NotWaiterToken()
    {
        using CancellationTokenSource lifetime = new();
        using CancellationTokenSource waiter = new();
        CancellationToken seen = CancellationToken.None;
        var cache = new AssetCache(
            (_, token) =>
            {
                seen = token;
                return new UniTaskCompletionSource<byte[]?>().Task;
            },
            () => new ImmediateSupervisor(lifetime.Token));

        UniTask<byte[]?> waiting = cache.GetBytesAsync(Filename, waiter.Token);

        Assert.That(seen, Is.EqualTo(lifetime.Token));
        Assert.That(waiting.Status, Is.EqualTo(UniTaskStatus.Pending));
    }
}
