#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MinesServer.Data;
using Kern.Core.Interfaces;
using NUnit.Framework;
using UnityEngine;

using Kern.Game.Inventory;

namespace Kern.Tests.Game;

public sealed class ItemRegistryTests
{
    private sealed class StubAssetLoader : IAssetLoader
    {
        private readonly Dictionary<string, Texture2D> _textures = new();
        private readonly HashSet<string> _failingRequests = new();

        public int TextureRequests { get; private set; }

        public event Action<IReadOnlyCollection<string>>? AssetsChanged;

        public int PendingAssetCount => 0;

        public int QueuedAssetCount => 0;

        public bool IsKnownMissing(string filename) => false;

        public void ReplaceAssets(IReadOnlyCollection<string> filenames) => AssetsChanged?.Invoke(filenames);

        public UniTask<byte[]?> GetAssetBytesAsync(string filename, CancellationToken cancellationToken = default) =>
            UniTask.FromResult<byte[]?>(null);

        public UniTask<byte[]?> GetAssetBytesAsync(string filename, string expectedETag, CancellationToken cancellationToken = default) =>
            UniTask.FromResult<byte[]?>(null);

        public UniTask<string> GetAssetPathAsync(string filename, CancellationToken cancellationToken = default) =>
            throw new FileNotFoundException(filename);

        public UniTask<AnimatedSpriteData> GetAnimatedSpritesAsync(string filename, CancellationToken cancellationToken = default) =>
            throw new FileNotFoundException(filename);

        public UniTask<Texture2D?> GetTextureAsync(string filename, CancellationToken cancellationToken = default)
        {
            TextureRequests++;
            if (_failingRequests.Remove(filename))
            {
                throw new InvalidOperationException("connection lost");
            }

            if (_textures.TryGetValue(filename, out Texture2D? texture))
            {
                return UniTask.FromResult<Texture2D?>(texture);
            }

            throw new FileNotFoundException(filename);
        }

        public void SetTexture(string filename, Texture2D texture) => _textures[filename] = texture;

        public void FailNextRequest(string filename) => _failingRequests.Add(filename);
    }

    [Test]
    public void GetIconAsync_BothNamesMissing_ReturnsNullAndCachesMiss()
    {
        var loader = new StubAssetLoader();
        var registry = new ItemRegistry(loader);

        Texture2D? first = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();
        Texture2D? second = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();

        Assert.That(first, Is.Null);
        Assert.That(second, Is.Null);
        // camel и lower ищутся один раз; повторный вызов берёт отрицательный кэш
        Assert.That(loader.TextureRequests, Is.EqualTo(2));
    }

    [Test]
    public void GetIconAsync_CamelNameMissing_FallsBackToLowerName()
    {
        var loader = new StubAssetLoader();
        var texture = new Texture2D(2, 2);
        loader.SetTexture("Visual/Items/emi.png", texture);
        var registry = new ItemRegistry(loader);

        Texture2D? icon = registry.GetIconAsync(ItemType.EMI).GetAwaiter().GetResult();

        Assert.That(icon, Is.SameAs(texture));
        Assert.That(loader.TextureRequests, Is.EqualTo(2));
    }

    [Test]
    public void GetIconAsync_Cached_ReturnsSameTextureWithoutNewRequests()
    {
        var loader = new StubAssetLoader();
        var texture = new Texture2D(2, 2);
        loader.SetTexture("Visual/Items/cred.png", texture);
        var registry = new ItemRegistry(loader);

        Texture2D? first = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();
        Texture2D? second = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();

        Assert.That(first, Is.SameAs(texture));
        Assert.That(second, Is.SameAs(texture));
        Assert.That(loader.TextureRequests, Is.EqualTo(1));
    }

    [Test]
    public void AssetsChanged_ItemIconFile_DropsCacheAndReloads()
    {
        var loader = new StubAssetLoader();
        var oldTexture = new Texture2D(2, 2);
        var newTexture = new Texture2D(2, 2);
        loader.SetTexture("Visual/Items/cred.png", oldTexture);
        var registry = new ItemRegistry(loader);

        Assert.That(registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult(), Is.SameAs(oldTexture));

        loader.SetTexture("Visual/Items/cred.png", newTexture);
        loader.ReplaceAssets(new[] { "Visual/Items/cred.png" });

        Assert.That(registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult(), Is.SameAs(newTexture));
        Assert.That(loader.TextureRequests, Is.EqualTo(2));
    }

    [Test]
    public void GetIconAsync_TransientFailure_DoesNotCacheMiss()
    {
        var loader = new StubAssetLoader();
        var texture = new Texture2D(2, 2);
        loader.SetTexture("Visual/Items/cred.png", texture);
        loader.FailNextRequest("Visual/Items/cred.png");
        var registry = new ItemRegistry(loader);

        Texture2D? afterFailure = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();
        Texture2D? afterRetry = registry.GetIconAsync(ItemType.Cred).GetAwaiter().GetResult();

        Assert.That(afterFailure, Is.Null);
        Assert.That(afterRetry, Is.SameAs(texture));
        Assert.That(loader.TextureRequests, Is.EqualTo(2));
    }

    [Test]
    public void GetName_ReturnsCatalogName_NotEnumName()
    {
        var registry = new ItemRegistry(new StubAssetLoader());

        string name = registry.GetName(ItemType.Cred);

        Assert.That(name, Is.Not.Empty);
        Assert.That(name, Is.Not.EqualTo(nameof(ItemType.Cred)));
    }

    [Test]
    public void GetDescription_ReturnsCatalogDescription()
    {
        var registry = new ItemRegistry(new StubAssetLoader());

        Assert.That(registry.GetDescription(ItemType.Cred), Is.Not.Empty);
    }

    [Test]
    public void AllTypes_ContainsCred()
    {
        var registry = new ItemRegistry(new StubAssetLoader());
        Assert.That(registry.AllTypes.Contains(ItemType.Cred), Is.True);
    }
}
