#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core.Interfaces;

namespace Kern.Game.Entities.Robots;

// Надетый облик сервер называет путём своей старой раскладки: Skin/fatty.png, Tail/default.png. Такого
// файла у него может и не быть (на Skin/fatty.png приходит пустой ответ), а превью в окнах и сам клиент
// используют Visual/Skin/Fatty.png и Visual/Tail/Default.png. Поэтому путь сервера показывается локальным
// файлом из той же папки с тем же именем без учёта регистра: то, что есть у клиента, с сервера не грузится.
internal sealed class RobotLookPaths
{
    private const string LocalRoot = "Visual/";
    private const string SkinFolder = "Skin/";
    private const string TailFolder = "Tail/";

    // «Пчела» — базовый скин робота, «бот-спот» — бота. Собственного спрайта у них нет,
    // окно респауна показывает обоих стандартным роботом.
    private static readonly IReadOnlyDictionary<string, string> s_localByServerPathWithoutSprite =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Skin/bee.png"] = "Visual/Skin/Standard.png",
            ["Skin/spot.png"] = "Visual/Skin/Standard.png",
        };

    private readonly string[] _skins;
    private readonly string[] _tails;

    public RobotLookPaths(IRuntimeAssetPaths assetPaths)
    {
        _skins = CollectLocal(assetPaths, SkinFolder);
        _tails = CollectLocal(assetPaths, TailFolder);
    }

    public string ResolveSkin(string serverPath) => Resolve(serverPath, SkinFolder, _skins);

    public string ResolveTail(string serverPath) => Resolve(serverPath, TailFolder, _tails);

    private static string[] CollectLocal(IRuntimeAssetPaths assetPaths, string folder)
    {
        string prefix = LocalRoot + folder;
        List<string> files = new();
        AddFrom(assetPaths.GetEmbeddedTextureFilenames());
        AddFrom(assetPaths.GetDummyWorldTextureFilenames());
        return files.ToArray();

        void AddFrom(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    files.Add(name);
                }
            }
        }
    }

    private static string Resolve(string serverPath, string folder, string[] localFiles)
    {
        if (s_localByServerPathWithoutSprite.TryGetValue(serverPath, out string? local))
        {
            return local;
        }

        string relativePath = serverPath.StartsWith(LocalRoot, StringComparison.OrdinalIgnoreCase)
            ? serverPath[LocalRoot.Length..]
            : serverPath;
        if (!relativePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            return serverPath;
        }

        string fileName = relativePath[folder.Length..];
        int fileNameStart = LocalRoot.Length + folder.Length;
        foreach (string localFile in localFiles)
        {
            if (localFile.Length - fileName.Length == fileNameStart &&
                localFile.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
            {
                return localFile;
            }
        }

        return serverPath;
    }
}
