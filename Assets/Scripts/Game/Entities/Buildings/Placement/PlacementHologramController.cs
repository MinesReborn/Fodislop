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
/// устанавливаемый предмет: спрайт здания (канвас арта ровно DX×DY клеток
/// с контентом на клетках футпринта) и/или круг радиуса (бомбы, пушка) —
/// следует за позицией и направлением игрока каждый тик.
/// Все данные — из каталога предметов (<see cref="IItemPlacementState"/>):
/// сетка футпринта с якорем и эффект поражения (радиус в полуклетках,
/// граница квадрата, дистанция центра). Вид превью выводится из этих данных;
/// цвета и путь к спрайтам — <see cref="PlacementHologramCatalog"/>.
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

    private HologramSpriteView? _spriteView;
    private HologramRadiusView? _circleView;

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

        // Вид превью и дистанция центра выводятся из данных каталога: геометрия
        // и эффект приходят из ItemCatalogPacket при входе в мир. Нет ни того
        // ни другого — сервер пометил предмет без превью.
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
                ShowBuilding(item, placement, anchorPosition);
                ShowCircle(item, placement.Effect!.Value, anchorCell, z);
                break;
            case PlacementHologramCatalog.HologramKind.Building:
                ShowBuilding(item, placement, anchorPosition);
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

    private void ShowBuilding(ItemType item, ItemPlacement placement, Vector3 anchorPosition)
    {
        EnsureSpriteLoaded(item);
        if (_spriteCache.TryGetValue(item, out Sprite? sprite) && sprite != null)
        {
            if (_spriteView == null)
            {
                _spriteView = _sceneObjects.Create<HologramSpriteView>(
                    "PlacementHologramSprite", RuntimeOwner.VisualEffects);
            }

            _spriteView.Show(sprite, CanvasPosition(placement, anchorPosition), PlacementHologramCatalog.SpriteAlpha);
            return;
        }

        // Спрайта нет (не положен на сервер или ещё грузится) — превью здания
        // не показывается: форму несёт только арт, клеточного фолбэка нет.
        _spriteView?.Hide();
    }

    /// <summary>
    /// Позиция канваса голограммы: центр сетки футпринта DX×DY относительно
    /// центра якорной клетки. Мир работает в юнитах «1 юнит = 1 клетка»
    /// (см. ServerToUnityPos), поэтому смещение добавляется в клетках без
    /// умножения. Канвас арта — ровно DX×DY клеток с контентом на клетках
    /// футпринта, поэтому выравнивание углом <c>якорь − (AnchorX, AnchorY)</c>
    /// эквивалентно совмещению центра канваса с центром сетки. Серверная Y
    /// растёт вниз, Unity Y — вверх: по Y инвертируем.
    /// </summary>
    private static Vector3 CanvasPosition(ItemPlacement placement, Vector3 anchorPosition)
    {
        float columnOffset = (placement.GridWidth - 1) * 0.5f - placement.AnchorX;
        float rowOffset = (placement.GridHeight - 1) * 0.5f - placement.AnchorY;
        return anchorPosition + new Vector3(columnOffset, -rowOffset);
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
        PlacementHologramCatalog.CollectRadiusCells(
            anchorCell,
            diffCells,
            radiusCells,
            _mapDataProvider.WorldWidth,
            _mapDataProvider.WorldHeight,
            _radiusCells);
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
        catch (Exception exception)
        {
            // Спрайта голограммы нет на сервере (файла нет или он пуст) —
            // превью здания скрыто; арт опционален, отсутствие — ожидаемое
            // состояние (как TryLoadOptionalTextureAsync у Building).
            Debug.LogWarning(
                $"[PlacementHologram] Optional hologram '{filename}' was skipped: {exception.Message}");
        }
    }

    private void HideBuilding()
    {
        _spriteView?.Hide();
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
