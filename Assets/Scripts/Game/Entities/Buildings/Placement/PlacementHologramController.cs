#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Kern.Core.Interfaces;
using Kern.Core.Lifecycle;
using Kern.Core.Models;
using Kern.Game.Inventory;
using Kern.Game.Player.Movement;
using Kern.World;
using MinesServer.Data;
using UnityEngine;
using VContainer.Unity;

namespace Kern.Game.Entities.Buildings.Placement;

/// <summary>
/// Превью установки предмета (голограмма). Пока в инвентаре выбран
/// устанавливаемый предмет: спрайт здания (или клеточный фолбэк, пока спрайта
/// нет на сервере) и/или круг радиуса (бомбы, пушка) — следует за позицией и
/// направлением игрока каждый тик.
/// Все данные — из SelectItemPacket (<see cref="IItemPlacementState"/>):
/// футпринт с якорем и словарём клеток (стены/двери/углы/дороги), эффект
/// поражения (радиус в полуклетках, граница квадрата, дистанция центра).
/// Вид превью выводится из этих данных; цвета и путь к спрайтам —
/// <see cref="PlacementHologramCatalog"/>.
/// </summary>
public sealed class PlacementHologramController : ITickable, IDisposable
{
    // Приём ClickPathRenderer: камера смотрит вдоль +Z, чуть меньший Z = ближе
    // к камере, превью гарантированно рисуется поверх клеток.
    private const float ZOffset = -0.05f;

    // Превью скрывается на ходу: логическая клетка на бегу опережает
    // сглаженное тело робота, и голограмма уезжала/искажалась. «Остановился» =
    // клетка не менялась дольше порога и тело доехало до её центра.
    private const float MovementSettleSeconds = 0.3f;
    private const float VisualSnapThresholdUnits = 0.35f;

    private readonly IInventoryModel _inventoryModel;
    private readonly IItemPlacementState _placementState;
    private readonly ILocalPlayerState _localPlayerState;
    private readonly IMapDataProvider _mapDataProvider;
    private readonly ISceneObjectFactory _sceneObjects;
    private readonly IAssetLoader _assetLoader;

    // ItemType → спрайт голограммы; null = загрузка выполнялась, спрайта на сервере нет.
    private readonly Dictionary<ItemType, Sprite?> _spriteCache = new();

    // ItemType → смещение спрайта относительно якоря (в юнитах Unity): центр
    // арт-контента совмещается с центром bbox клеток тела (стены/двери/углы).
    // У зданий с чётным размером тела центр bbox лежит между клетками, поэтому
    // спрайт сдвигается на полклетки от центра якорной клетки.
    private readonly Dictionary<ItemType, Vector2> _artOffsets = new();
    private readonly List<Vector3> _fallbackCellCenters = new();

    private HologramSpriteView? _spriteView;
    private HologramRadiusView? _circleView;
    private HologramCellFallbackView? _cellView;

    private ItemType? _fallbackItem;
    private bool _cellFallbackShown;
    private Vector2Int _fallbackAnchorCell;
    private float _fallbackZ;
    private bool _circleShown;
    private ItemType? _radiusItem;
    private Vector2Int _radiusAnchorCell;
    private float _radiusZ;
    private readonly List<Vector2Int> _radiusCells = new();
    private Vector2Int _lastSeenPlayerPosition;
    private float _lastPlayerPositionChangeTime;

    public PlacementHologramController(
        IInventoryModel inventoryModel,
        IItemPlacementState placementState,
        ILocalPlayerState localPlayerState,
        IMapDataProvider mapDataProvider,
        ISceneObjectFactory sceneObjects,
        IAssetLoader assetLoader)
    {
        _inventoryModel = inventoryModel;
        _placementState = placementState;
        _localPlayerState = localPlayerState;
        _mapDataProvider = mapDataProvider;
        _sceneObjects = sceneObjects;
        _assetLoader = assetLoader;
    }

    public void Tick()
    {
        ILocalPlayer? player = _localPlayerState.Current;
        if (player == null || !player.IsGameplayVisible)
        {
            HideAll();
            return;
        }

        if (IsRobotMoving(player))
        {
            HideAll();
            return;
        }

        if (_inventoryModel.SelectedItem is not { } item)
        {
            HideAll();
            return;
        }

        // Вид превью и дистанция центра выводятся из данных пакета: геометрия
        // и эффект приходят из SelectItemPacket. Нет ни того ни другого —
        // сервер ещё не ответил на выбор или пометил предмет без превью.
        if (!_placementState.TryGet(item, out ItemPlacement placement) ||
            (!placement.IsPlaceable && placement.Effect is null))
        {
            HideAll();
            return;
        }

        PlacementHologramCatalog.HologramKind kind = PlacementHologramCatalog.GetKind(
            placement.IsPlaceable, placement.Effect);
        int anchorDistance = placement.EffectCenterDistance;

        Vector2Int anchorCell = player.Position +
            PlayerDirectionMapping.DirectionToDigOffset(player.LastDirection) * anchorDistance;
        float z = player.transform.position.z + ZOffset;
        Vector3 anchorPosition = WorldCoordinateConverter.ServerToUnityPos(
            anchorCell.x, anchorCell.y, _mapDataProvider.WorldHeight, z);

        switch (kind)
        {
            case PlacementHologramCatalog.HologramKind.Radius:
                HideBuilding();
                ShowCircle(item, placement.Effect!.Value, anchorCell, z);
                break;
            case PlacementHologramCatalog.HologramKind.BuildingWithRadius:
                ShowBuilding(item, placement, anchorPosition, anchorCell, z);
                ShowCircle(item, placement.Effect!.Value, anchorCell, z);
                break;
            case PlacementHologramCatalog.HologramKind.Building:
                ShowBuilding(item, placement, anchorPosition, anchorCell, z);
                HideCircle();
                break;
        }
    }

    public void Dispose()
    {
        if (_spriteView != null)
        {
            UnityEngine.Object.Destroy(_spriteView.gameObject);
            _spriteView = null;
        }

        if (_circleView != null)
        {
            UnityEngine.Object.Destroy(_circleView.gameObject);
            _circleView = null;
        }

        if (_cellView != null)
        {
            UnityEngine.Object.Destroy(_cellView.gameObject);
            _cellView = null;
        }

        foreach (Sprite? sprite in _spriteCache.Values)
        {
            if (sprite != null)
            {
                UnityEngine.Object.Destroy(sprite);
            }
        }

        _spriteCache.Clear();
    }

    /// <summary>Робот движется: логическая клетка менялась недавно или
    /// сглаженное тело ещё не доехало до её центра. На ходу превью скрыто —
    /// голограмма, привязанная к логической клетке, уезжала от робота.</summary>
    private bool IsRobotMoving(ILocalPlayer player)
    {
        if (player.Position != _lastSeenPlayerPosition)
        {
            _lastSeenPlayerPosition = player.Position;
            _lastPlayerPositionChangeTime = Time.time;
        }

        if (Time.time - _lastPlayerPositionChangeTime < MovementSettleSeconds)
        {
            return true;
        }

        Vector3 logical = WorldCoordinateConverter.ServerToUnityPos(
            player.Position.x, player.Position.y, _mapDataProvider.WorldHeight,
            player.transform.position.z);
        return (player.transform.position - logical).sqrMagnitude >
            VisualSnapThresholdUnits * VisualSnapThresholdUnits;
    }

    private void ShowBuilding(ItemType item, ItemPlacement placement, Vector3 anchorPosition, Vector2Int anchorCell, float z)
    {
        EnsureSpriteLoaded(item);
        if (_spriteCache.TryGetValue(item, out Sprite? sprite) && sprite != null)
        {
            if (_spriteView == null)
            {
                _spriteView = _sceneObjects.Create<HologramSpriteView>(
                    "PlacementHologramSprite", RuntimeOwner.VisualEffects);
            }

            _spriteView.Show(sprite, anchorPosition + (Vector3)GetArtOffset(item, placement), PlacementHologramCatalog.SpriteAlpha);
            HideCellFallback();
            return;
        }

        // Спрайта нет (не положен на сервер или ещё грузится) — клеточный фолбэк.
        _spriteView?.Hide();
        ShowCellFallback(item, placement, anchorCell, z);
    }

    private void ShowCellFallback(ItemType item, ItemPlacement placement, Vector2Int anchorCell, float z)
    {
        if (_cellFallbackShown && _fallbackItem == item &&
            _fallbackAnchorCell == anchorCell && _fallbackZ == z)
        {
            return;
        }

        CollectFallbackCellCenters(placement, anchorCell, z);
        if (_cellView == null)
        {
            _cellView = _sceneObjects.Create<HologramCellFallbackView>(
                "PlacementHologramCells", RuntimeOwner.VisualEffects);
        }

        _cellView.Show(_fallbackCellCenters);
        _cellFallbackShown = true;
        _fallbackItem = item;
        _fallbackAnchorCell = anchorCell;
        _fallbackZ = z;
    }

    private void CollectFallbackCellCenters(ItemPlacement placement, Vector2Int anchorCell, float z)
    {
        _fallbackCellCenters.Clear();
        int worldHeight = _mapDataProvider.WorldHeight;
        int width = placement.GridWidth;
        for (int i = 0; i < placement.CellTypes.Length; i++)
        {
            // Дорогу пака голограмма не подсвечивает (конвенция арта и фолбэка):
            // показываем стены, углы, двери и зачищаемые клетки; золотая дорога
            // подсвечивается, как и в зеркале строк раньше.
            PlacementCellType cell = placement.CellTypes[i];
            if (cell is PlacementCellType.None or PlacementCellType.Road)
            {
                continue;
            }

            int row = i / width;
            int column = i % width;
            int serverX = anchorCell.x + column - placement.AnchorX;
            int serverY = anchorCell.y + row - placement.AnchorY;
            _fallbackCellCenters.Add(WorldCoordinateConverter.ServerToUnityPos(serverX, serverY, worldHeight, z));
        }
    }

    /// <summary>
    /// Смещение спрайта относительно центра якорной клетки (юниты Unity):
    /// центр bbox клеток тела (словарь клеток пакета, без дорог) минус центр
    /// якорной клетки. У чётных по размеру зданий (Resp, Clans — полклетки
    /// вниз; Up, Storage — полклетки вверх) он отличен от нуля, у нечётных
    /// симметричных равен нулю. Пустой футпринт — считаем арт отцентрованным
    /// на якорь (смещение нулевое).
    /// </summary>
    private Vector2 GetArtOffset(ItemType item, ItemPlacement placement)
    {
        if (_artOffsets.TryGetValue(item, out Vector2 offset))
        {
            return offset;
        }

        offset = Vector2.zero;
        int width = placement.GridWidth;
        int minX = int.MaxValue;
        int minY = int.MaxValue;
        int maxX = int.MinValue;
        int maxY = int.MinValue;
        for (int i = 0; i < placement.CellTypes.Length; i++)
        {
            PlacementCellType cell = placement.CellTypes[i];
            if (cell is PlacementCellType.None or PlacementCellType.Road)
            {
                continue;
            }

            int column = i % width;
            int row = i / width;
            minX = Math.Min(minX, column);
            maxX = Math.Max(maxX, column);
            minY = Math.Min(minY, row);
            maxY = Math.Max(maxY, row);
        }

        if (minX <= maxX)
        {
            float offsetX = ((minX + maxX + 1) * 0.5f) - (placement.AnchorX + 0.5f);
            float offsetY = ((minY + maxY + 1) * 0.5f) - (placement.AnchorY + 0.5f);
            // Серверная Y растёт вниз, Unity Y — вверх: по Y инвертируем.
            offset = new Vector2(offsetX, -offsetY);
        }

        _artOffsets[item] = offset;
        return offset;
    }

    private void ShowCircle(ItemType item, ItemEffect effect, Vector2Int anchorCell, float z)
    {
        int diffCells = effect.DiffCells;
        float radiusCells = effect.RadiusCells;
        if (_circleShown && _radiusItem == item &&
            _radiusAnchorCell == anchorCell && _radiusZ == z)
        {
            return;
        }

        CollectRadiusCells(anchorCell, diffCells, radiusCells);
        if (_circleView == null)
        {
            _circleView = _sceneObjects.Create<HologramRadiusView>(
                "PlacementHologramRadius", RuntimeOwner.VisualEffects);
        }

        _circleView.Show(_radiusCells, _mapDataProvider.WorldWidth, _mapDataProvider.WorldHeight, z);
        _circleShown = true;
        _radiusItem = item;
        _radiusAnchorCell = anchorCell;
        _radiusZ = z;
    }

    /// <summary>
    /// Клетки, которые затронет предмет — точная копия серверных циклов:
    /// квадрат ±diff от клетки центра, внутри остаются клетки с целым
    /// dx²+dy² ≤ radius². Клетки вне карты пропускаются.
    /// </summary>
    private void CollectRadiusCells(Vector2Int anchorCell, int diffCells, float radiusCells)
    {
        _radiusCells.Clear();
        int worldWidth = _mapDataProvider.WorldWidth;
        int worldHeight = _mapDataProvider.WorldHeight;
        float radiusSquared = radiusCells * radiusCells;
        for (int dx = -diffCells; dx <= diffCells; dx++)
        {
            for (int dy = -diffCells; dy <= diffCells; dy++)
            {
                if (dx * dx + dy * dy > radiusSquared ||
                    anchorCell.x + dx < 0 || anchorCell.x + dx >= worldWidth ||
                    anchorCell.y + dy < 0 || anchorCell.y + dy >= worldHeight)
                {
                    continue;
                }

                _radiusCells.Add(new Vector2Int(anchorCell.x + dx, anchorCell.y + dy));
            }
        }
    }

    private void EnsureSpriteLoaded(ItemType item)
    {
        if (_spriteCache.ContainsKey(item))
        {
            return;
        }

        _spriteCache[item] = null;
        LoadSpriteAsync(item).Forget();
    }

    private async UniTaskVoid LoadSpriteAsync(ItemType item)
    {
        string filename = PlacementHologramCatalog.GetHologramAssetName(item);
        try
        {
            Texture2D? texture = await _assetLoader.GetTextureAsync(filename);
            if (texture == null)
            {
                return;
            }

            _spriteCache[item] = Sprite.Create(
                texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                RenderingConstants.CELL_SIZE);
        }
        catch (OperationCanceledException)
        {
        }
        catch (FileNotFoundException)
        {
            // Спрайта голограммы нет на сервере — превью остаётся клеточным (по плану).
        }
    }

    private void HideBuilding()
    {
        _spriteView?.Hide();
        HideCellFallback();
    }

    private void HideCellFallback()
    {
        _cellView?.Hide();
        _cellFallbackShown = false;
        _fallbackItem = null;
    }

    private void HideCircle()
    {
        _circleView?.Hide();
        _circleShown = false;
    }

    private void HideAll()
    {
        HideBuilding();
        HideCircle();
    }
}
