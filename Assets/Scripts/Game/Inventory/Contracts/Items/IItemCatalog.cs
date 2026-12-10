#nullable enable

using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MinesServer.Data;
using UnityEngine;

namespace Kern.Core.Interfaces;

public interface IItemCatalog
{
    IEnumerable<ItemType> AllTypes { get; }

    string GetName(ItemType type);

    string GetDescription(ItemType type);

    /// <summary>
    /// Иконка предмета приезжает с сервера, как текстуры клеток: манифест WorldInit
    /// содержит Visual/Items/**, повторные вызовы отдают закэшированную текстуру.
    /// Файла нет на сервере — null; сеть недоступна — null без запоминания промаха.
    /// </summary>
    UniTask<Texture2D?> GetIconAsync(ItemType type, CancellationToken cancellationToken = default);
}
