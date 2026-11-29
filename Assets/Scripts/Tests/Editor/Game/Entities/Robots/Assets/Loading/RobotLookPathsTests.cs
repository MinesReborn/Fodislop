#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Kern.AssetPipeline.Loading;
using Kern.Core.Interfaces;
using Kern.Game.Entities.Robots;
using NUnit.Framework;

namespace Kern.Tests.Game;

/// <summary>
/// Путь облика из RobotInfoPacket показывается локальным файлом с тем же именем. Проверка идёт по
/// настоящему каталогу текстур: скина, которого в нём нет, с сервера не придёт.
/// </summary>
[TestFixture]
public sealed class RobotLookPathsTests
{
    private sealed class CatalogAssetPaths : IRuntimeAssetPaths
    {
        private readonly IReadOnlyList<string> _textures;

        public CatalogAssetPaths(IReadOnlyList<string> textures)
        {
            _textures = textures;
        }

        public UniTask EnsureReadyAsync() => UniTask.CompletedTask;

        public IReadOnlyList<string> GetEmbeddedTextureFilenames() => Array.Empty<string>();

        public IReadOnlyList<string> GetDummyWorldTextureFilenames() => _textures;

        public byte[]? GetTextureBytes(string relativePath) => null;

        public UniTask<IReadOnlyList<string>> GetAudioBankFilenamesAsync() =>
            UniTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        public UniTask<byte[]?> GetAudioBankBytesAsync(string relativePath) =>
            UniTask.FromResult<byte[]?>(null);
    }

    [TestCase("Skin/bee.png", "Visual/Skin/Bee.png")]
    [TestCase("Skin/spot.png", "Visual/Skin/Spot.png")]
    [TestCase("Skin/fatty.png", "Visual/Skin/Fatty.png")]
    [TestCase("Skin/Standard.png", "Visual/Skin/Standard.png")]
    public void ServerSkinPath_IsShownByLocalFile(string serverPath, string localFile)
    {
        var paths = new RobotLookPaths(new CatalogAssetPaths(PublishedLocalTextures()));

        Assert.That(paths.ResolveSkin(serverPath), Is.EqualTo(localFile));
    }

    [TestCase("Tail/default.png", "Visual/Tail/Default.png")]
    [TestCase("Tail/Red.png", "Visual/Tail/Red.png")]
    public void ServerTailPath_IsShownByLocalFile(string serverPath, string localFile)
    {
        var paths = new RobotLookPaths(new CatalogAssetPaths(PublishedLocalTextures()));

        Assert.That(paths.ResolveTail(serverPath), Is.EqualTo(localFile));
    }

    private static string[] PublishedLocalTextures()
    {
        IReadOnlyDictionary<string, string> dummyWorld =
            TextureDeliveryCatalog.Read(TextureDeliveryCatalog.AssetPath).DummyWorld;
        return dummyWorld.Values.ToArray();
    }
}
