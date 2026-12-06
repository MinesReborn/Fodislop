#nullable enable

using System.Collections;
using System.Collections.Generic;
using Kern.Core.Interfaces;
using Kern.Core.Models;
using Kern.Game.Inventory;
using MinesServer.Data;
using MinesServer.Networking.Server.Packets.Inventory;
using NUnit.Framework;
using UnityEngine;

using Kern.Networking.Processing;

namespace Kern.Tests.Networking;

[TestFixture]
public class InventoryProcessorTests
{
    private static readonly ItemType[] s_knownTypes =
    new[] {

        ItemType.Rem,
        ItemType.Battery,
        ItemType.Nano,

    };

    private InventoryModel _model = null!;
    private ItemPlacementState _placements = null!;
    private InventoryProcessor _processor = null!;

    [SetUp]
    public void SetUp()
    {
        _model = new InventoryModel();
        _placements = new ItemPlacementState();
        _processor = new InventoryProcessor(_model, _placements, new StubItemCatalog(s_knownTypes));
    }

    [Test]
    public void Process_FullSnapshot_AddsAllTypes()
    {
        var changes = new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 10 },
            { ItemType.Battery, 5 },
            { ItemType.Nano, 1 },
        };

        _processor.Process(new InventoryPacket(changes));

        Assert.That(_model.OrderedTypes, Is.EquivalentTo(changes.Keys));
        Assert.AreEqual(10, _model.GetQuantity(ItemType.Rem));
        Assert.AreEqual(5, _model.GetQuantity(ItemType.Battery));
        Assert.AreEqual(1, _model.GetQuantity(ItemType.Nano));
    }

    [Test]
    public void Process_FullSnapshot_CountEqualsKnownTypeCount_UsesAbsoluteSet()
    {
        // Три известных типа в снимке — это полный набор (≥ KnownTypes.Length),
        // даже если из модели выпал какой-то прежний тип: он исчезает.
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 10 },
            { ItemType.Battery, 5 },
        });

        var changes = new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 10 },
            { ItemType.Nano, 7 },
            { ItemType.Battery, 0 },
        };

        _processor.Process(new InventoryPacket(changes));

        Assert.That(_model.OrderedTypes, Is.EquivalentTo(new[] { ItemType.Rem, ItemType.Nano }));
        Assert.AreEqual(0, _model.GetQuantity(ItemType.Battery));
    }

    [Test]
    public void Process_MiniSnapshot_UpdatesOnlyListedTypes()
    {
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 10 },
            { ItemType.Battery, 5 },
        });

        var changes = new Dictionary<ItemType, long> { { ItemType.Rem, 25 } };

        _processor.Process(new InventoryPacket(changes));

        Assert.AreEqual(25, _model.GetQuantity(ItemType.Rem));
        Assert.AreEqual(5, _model.GetQuantity(ItemType.Battery), "Mini update must leave unlisted types untouched.");
    }

    [Test]
    public void Process_MiniSnapshot_RemovesItemWhenQuantityZeroOrNegative()
    {
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 10 },
            { ItemType.Battery, 5 },
        });

        var changes = new Dictionary<ItemType, long> { { ItemType.Rem, 0 } };

        _processor.Process(new InventoryPacket(changes));

        Assert.AreEqual(0, _model.GetQuantity(ItemType.Rem));
        Assert.AreEqual(5, _model.GetQuantity(ItemType.Battery));
    }

    [Test]
    public void Process_SelectItemPacket_AppliesMetadataToThatType()
    {
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long> { { ItemType.Rem, 1 } });

        var packet = MetadataPacket(ItemType.Rem, "Super Pickaxe", "Mines instantly");

        _processor.Process(packet);

        var item = _model.GetItem(ItemType.Rem);
        Assert.IsNotNull(item);
        Assert.AreEqual("Super Pickaxe", item!.Name);
        Assert.AreEqual("Mines instantly", item.Description);
    }

    [Test]
    public void Process_LateSelectItemPacket_UpdatesMatchingTypeWithoutChangingOtherItems()
    {
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long>
        {
            { ItemType.Rem, 1 },
            { ItemType.Battery, 1 },
        });
        _model.ApplyItemMetadata(ItemType.Battery, "Scanner", "Scans nearby objects");

        _processor.Process(MetadataPacket(ItemType.Rem, "Super Pickaxe", "Mines instantly"));

        Assert.AreEqual("Super Pickaxe", _model.GetItem(ItemType.Rem)!.Name);
        Assert.AreEqual("Mines instantly", _model.GetItem(ItemType.Rem)!.Description);
        Assert.AreEqual("Scanner", _model.GetItem(ItemType.Battery)!.Name);
        Assert.IsNull(_model.SelectedItem);
    }

    [Test]
    public void Process_SelectItemPacket_IgnoresUnknownType()
    {
        var packet = MetadataPacket(ItemType.Nano, "x", "y");

        Assert.DoesNotThrow(() => _processor.Process(packet));
        Assert.IsNull(_model.GetItem(ItemType.Nano));
    }

    [Test]
    public void Process_DeselectItemPacket_ClearsSelection()
    {
        _model.ApplyFullSnapshot(new Dictionary<ItemType, long> { { ItemType.Rem, 1 } });
        _model.Select(ItemType.Rem);
        Assert.AreEqual(ItemType.Rem, _model.SelectedItem);

        _processor.Process(new DeselectItemPacket());

        Assert.IsNull(_model.SelectedItem);
        Assert.IsFalse(_model.HasSelectedItem);
    }

    [Test]
    public void BeginBatch_EndBatch_CoalescesMultipleInventoryChangesIntoSingleOnItemsChanged()
    {
        int itemsChangedCount = 0;
        _model.OnItemsChanged += () => itemsChangedCount++;

        _processor.BeginBatch();
        _processor.Process(new InventoryPacket(new Dictionary<ItemType, long> { { ItemType.Rem, 1 } }));
        _processor.Process(new InventoryPacket(new Dictionary<ItemType, long> { { ItemType.Battery, 5 } }));
        _processor.Process(MetadataPacket(ItemType.Rem, "Custom Rem", "Custom Desc"));
        Assert.AreEqual(0, itemsChangedCount);

        _processor.EndBatch();
        Assert.AreEqual(1, itemsChangedCount);
        Assert.AreEqual(1, _model.GetQuantity(ItemType.Rem));
        Assert.AreEqual(5, _model.GetQuantity(ItemType.Battery));
        Assert.AreEqual("Custom Rem", _model.GetItem(ItemType.Rem)?.Name);
    }

    [Test]
    public void Process_SelectItemPacket_StoresPlacementGeometryCellsAndEffect()
    {
        // Сетка 2x2: якорь в (1, 0), словарь клеток едет ровно на DX*DY
        // клетки, радиус эффекта — в полуклетках (7 → 3.5).
        _processor.Process(new SelectItemPacket(
            ItemType.Rem,
            "Resp",
            "desc",
            2,
            2,
            1,
            false,
            new BitArray(new[] { 0b1010 }),
            AnchorX: 1,
            AnchorY: 0,
            CellTypes: new[]
            {
                PlacementCellType.None,
                PlacementCellType.Wall,
                PlacementCellType.Road,
                PlacementCellType.Door,
            },
            HasEffect: true,
            RadiusHalfCells: 7,
            DiffCells: 3,
            CenterDistance: 1));

        Assert.That(_placements.TryGet(ItemType.Rem, out ItemPlacement placement), Is.True);
        Assert.AreEqual(2, placement.GridWidth);
        Assert.AreEqual(2, placement.GridHeight);
        Assert.AreEqual(1, placement.AnchorDistance);
        Assert.AreEqual(1, placement.AnchorX);
        Assert.AreEqual(0, placement.AnchorY);
        Assert.IsFalse(placement.Rotating);
        Assert.AreEqual(4, placement.CellTypes.Length);
        Assert.AreEqual(PlacementCellType.None, placement.CellTypes[0]);
        Assert.AreEqual(PlacementCellType.Wall, placement.CellTypes[1]);
        Assert.AreEqual(PlacementCellType.Road, placement.CellTypes[2]);
        Assert.AreEqual(PlacementCellType.Door, placement.CellTypes[3]);
        Assert.That(placement.Effect, Is.Not.Null);
        Assert.AreEqual(3.5f, placement.Effect!.Value.RadiusCells);
        Assert.AreEqual(3, placement.Effect.Value.DiffCells);
        Assert.AreEqual(1, placement.Effect.Value.CenterDistance);
        // У ставящегося предмета центр превью — якорная клетка.
        Assert.AreEqual(1, placement.EffectCenterDistance);
    }

    [Test]
    public void Process_SelectItemPacket_BombCarriesEffectWithoutGeometry()
    {
        // Бомбы приходят с нулевой геометрией и эффектом: превью — круг
        // в клетке перед игроком (CenterDistance), без клеточного фолбэка.
        _processor.Process(new SelectItemPacket(
            ItemType.PlasmBomb,
            "Плазменная бомба",
            "desc",
            0,
            0,
            0,
            false,
            new BitArray(0),
            AnchorX: 0,
            AnchorY: 0,
            CellTypes: System.Array.Empty<PlacementCellType>(),
            HasEffect: true,
            RadiusHalfCells: 7,
            DiffCells: 3,
            CenterDistance: 1));

        Assert.That(_placements.TryGet(ItemType.PlasmBomb, out ItemPlacement placement), Is.True);
        Assert.IsFalse(placement.IsPlaceable);
        Assert.IsEmpty(placement.CellTypes);
        Assert.That(placement.Effect, Is.Not.Null);
        Assert.AreEqual(3.5f, placement.Effect!.Value.RadiusCells);
        Assert.AreEqual(3, placement.Effect.Value.DiffCells);
        Assert.AreEqual(1, placement.EffectCenterDistance);
    }

    [Test]
    public void Process_ItemCatalogPacket_PrefillsMetadataAndPlacement()
    {
        // Каталог при входе в мир префиллит метаданные и геометрию всех типов:
        // радиус пушки известен без выбора предмета (Effect в полуклетках).
        _processor.Process(new ItemCatalogPacket(
        [
            new ItemMetadataEntry(ItemType.Rem, "Ремонт", "desc", Rotating: true,
                HasPlacement: false, DX: 0, DY: 0, Distance: 0, AnchorX: 0, AnchorY: 0,
                CellTypes: System.Array.Empty<PlacementCellType>(),
                HasEffect: false, RadiusHalfCells: 0, DiffCells: 0, CenterDistance: 0),
            new ItemMetadataEntry(ItemType.Gun, "Пушка", "desc", Rotating: false,
                HasPlacement: true, DX: 3, DY: 3, Distance: 2, AnchorX: 1, AnchorY: 1,
                CellTypes: new[]
                {
                    PlacementCellType.Road, PlacementCellType.Wall, PlacementCellType.Road,
                    PlacementCellType.Wall, PlacementCellType.Door, PlacementCellType.Wall,
                    PlacementCellType.Road, PlacementCellType.Wall, PlacementCellType.Road,
                },
                HasEffect: true, RadiusHalfCells: 40, DiffCells: 20, CenterDistance: 2),
        ]));

        Assert.AreEqual("Ремонт", _model.GetItem(ItemType.Rem)?.Name);
        Assert.That(_placements.TryGet(ItemType.Gun, out ItemPlacement gun), Is.True);
        Assert.Multiple(() =>
        {
            Assert.AreEqual(3, gun.GridWidth);
            Assert.AreEqual(2, gun.AnchorDistance);
            Assert.AreEqual(1, gun.AnchorX);
            Assert.AreEqual(1, gun.AnchorY);
            Assert.AreEqual(9, gun.CellTypes.Length);
            Assert.That(gun.Effect, Is.Not.Null);
            Assert.AreEqual(20f, gun.Effect!.Value.RadiusCells);
            Assert.AreEqual(20, gun.Effect.Value.DiffCells);
            Assert.AreEqual(2, gun.Effect.Value.CenterDistance);
        });
    }

    /// <summary>Метаданные без геометрии и эффекта — частый случай расходников.</summary>
    private static SelectItemPacket MetadataPacket(ItemType item, string name, string description) => new(
        item,
        name,
        description,
        DX: 0,
        DY: 0,
        Distance: 0,
        Rotating: false,
        Highlight: new BitArray(0),
        AnchorX: 0,
        AnchorY: 0,
        CellTypes: System.Array.Empty<PlacementCellType>(),
        HasEffect: false,
        RadiusHalfCells: 0,
        DiffCells: 0,
        CenterDistance: 0);

    private sealed class StubItemCatalog : IItemCatalog
    {
        private readonly IEnumerable<ItemType> _knownTypes;

        public StubItemCatalog(IEnumerable<ItemType> knownTypes) => _knownTypes = knownTypes;

        public IEnumerable<ItemType> AllTypes => _knownTypes;

        public string GetName(ItemType type) => type.ToString();

        public string GetDescription(ItemType type) => string.Empty;

        public Texture2D? GetIcon(ItemType type) => null;
    }
}
