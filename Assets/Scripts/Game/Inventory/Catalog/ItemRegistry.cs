#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using MinesServer.Data;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using UnityEngine;

namespace Kern.Game.Inventory;

public sealed class ItemRegistry : IItemCatalog
{
    private const string TAG = "[ItemRegistry]";
    private const string IconDirectory = "Visual/Items/";

    private readonly IAssetLoader _assets;
    private readonly Dictionary<ItemType, Texture2D?> _iconCache = new();
    private readonly Dictionary<ItemType, UniTaskCompletionSource<Texture2D?>> _iconTasks = new();
    private readonly HashSet<ItemType> _missingIconWarned = new();

    public ItemRegistry(IAssetLoader assets)
    {
        _assets = assets;
        _assets.AssetsChanged += HandleAssetsChanged;
    }

    // Локальный справочник: русское название и описание предмета. Серверные
    // метаданные (SelectItemPacket) имеют приоритет — этот текст используется,
    // пока метаданные не пришли или пришли пустыми.
    public string GetName(ItemType type) => ItemInfoCatalog.GetItemInfo(type).Name;

    public string GetDescription(ItemType type) => ItemInfoCatalog.GetItemInfo(type).Desc;

    public IEnumerable<ItemType> AllTypes => (ItemType[])System.Enum.GetValues(typeof(ItemType));

    public UniTask<Texture2D?> GetIconAsync(ItemType type, CancellationToken cancellationToken = default)
    {
        if (_iconCache.TryGetValue(type, out Texture2D? cached))
        {
            return UniTask.FromResult(cached);
        }

        if (_iconTasks.TryGetValue(type, out UniTaskCompletionSource<Texture2D?>? pending))
        {
            return pending.Task;
        }

        // Загрузку не отменяем по токену вызывающего: слоты пересобираются при
        // каждом изменении инвентаря, а байты всё равно лягут в кэш и пригодятся
        // следующей перестройке. Отменять можно только ожидание, не загрузку.
        pending = new UniTaskCompletionSource<Texture2D?>();
        _iconTasks.Add(type, pending);
        LoadAndPublishIconAsync(type, pending).Forget();
        return pending.Task;
    }

    private async UniTaskVoid LoadAndPublishIconAsync(ItemType type, UniTaskCompletionSource<Texture2D?> completion)
    {
        try
        {
            (string camelFileName, string lowerFileName) = GetIconFileNames(type);

            // Файла нет на сервере — «нет иконки», а не ошибка: GetTextureAsync
            // бросает FileNotFoundException только для отсутствующих ассетов.
            Texture2D? texture;
            try
            {
                texture = await _assets.GetTextureAsync(camelFileName);
            }
            catch (FileNotFoundException)
            {
                texture = await _assets.GetTextureAsync(lowerFileName);
            }

            _iconCache[type] = texture;
            if (texture == null)
            {
                if (_missingIconWarned.Add(type))
                {
                    Debug.Log($"{TAG} Server has no icon for item type '{type}' (searched {camelFileName})");
                }
            }
            else
            {
                _missingIconWarned.Remove(type);
            }

            completion.TrySetResult(texture);
        }
        catch (FileNotFoundException)
        {
            // Промах по нижнему имени — честное отсутствие иконки.
            _iconCache[type] = null;
            if (_missingIconWarned.Add(type))
            {
                Debug.Log($"{TAG} Server has no icon for item type '{type}'");
            }

            completion.TrySetResult(null);
        }
        catch (Exception exception)
        {
            // Сбой сети или декода — не запоминаем: следующая перестройка слотов
            // повторит загрузку, серверные окна поступают так же.
            if (_missingIconWarned.Add(type))
            {
                Debug.LogWarning($"{TAG} Icon load for item type '{type}' failed, will retry on next refresh. {exception.Message}");
            }

            completion.TrySetResult(null);
        }
        finally
        {
            _iconTasks.Remove(type);
        }
    }

    private void HandleAssetsChanged(IReadOnlyCollection<string> filenames)
    {
        // Сервер заменил иконку посреди игры: сбрасываем кэш, следующая
        // перестройка слотов перезагрузит её — как Building.cs для зданий.
        foreach (string filename in filenames)
        {
            if (!filename.StartsWith(IconDirectory, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (ItemType type in AllTypes)
            {
                (string camelFileName, string lowerFileName) = GetIconFileNames(type);
                if (filename == camelFileName || filename == lowerFileName)
                {
                    _iconCache.Remove(type);
                    _missingIconWarned.Remove(type);
                }
            }
        }
    }

    private static (string CamelFileName, string LowerFileName) GetIconFileNames(ItemType type)
    {
        string typeName = type.ToString();
        string camelName = string.Create(typeName.Length, typeName, static (span, state) =>
        {
            state.AsSpan().CopyTo(span);
            span[0] = char.ToLowerInvariant(span[0]);
        });

        return ($"{IconDirectory}{camelName}.png", $"{IconDirectory}{typeName.ToLowerInvariant()}.png");
    }
}
