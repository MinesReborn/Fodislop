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

        var packet = new SelectItemPacket(
            ItemType.Rem,
            "Super Pickaxe",
            "Mines instantly",
            0,
            0,
            0,
            false,
            new BitArray(8));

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

        _processor.Process(new SelectItemPacket(
            ItemType.Rem,
            "Super Pickaxe",
            "Mines instantly",
            0,
            0,
            0,
            false,
            new BitArray(8)));

        Assert.AreEqual("Super Pickaxe", _model.GetItem(ItemType.Rem)!.Name);
        Assert.AreEqual("Mines instantly", _model.GetItem(ItemType.Rem)!.Description);
        Assert.AreEqual("Scanner", _model.GetItem(ItemType.Battery)!.Name);
        Assert.IsNull(_model.SelectedItem);
    }

    [Test]
    public void Process_SelectItemPacket_IgnoresUnknownType()
    {
        var packet = new SelectItemPacket(
            ItemType.Nano,
            "x",
            "y",
            0,
            0,
            0,
            false,
            new BitArray(8));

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
        _processor.Process(new SelectItemPacket(ItemType.Rem, "Custom Rem", "Custom Desc", 0, 0, 0, false, new BitArray(8)));
        Assert.AreEqual(0, itemsChangedCount);

        _processor.EndBatch();
        Assert.AreEqual(1, itemsChangedCount);
        Assert.AreEqual(1, _model.GetQuantity(ItemType.Rem));
        Assert.AreEqual(5, _model.GetQuantity(ItemType.Battery));
        Assert.AreEqual("Custom Rem", _model.GetItem(ItemType.Rem)?.Name);
    }

    [Test]
    public void Process_SelectItemPacket_StoresPlacementGeometryClampedToGrid()
    {
        // Битмаска 0b1010 (32 бита после выравнивания при кодировании) при
        // сетке 2x2: храниться должны ровно DX*DY = 4 первых бита.
        _processor.Process(new SelectItemPacket(
            ItemType.Rem,
            "Resp",
            "desc",
            2,
            2,
            1,
            false,
            new BitArray(new[] { 0b1010 })));

        Assert.That(_placements.TryGet(ItemType.Rem, out ItemPlacement placement), Is.True);
        Assert.AreEqual(2, placement.GridWidth);
        Assert.AreEqual(2, placement.GridHeight);
        Assert.AreEqual(1, placement.AnchorDistance);
        Assert.IsFalse(placement.Rotating);
        Assert.AreEqual(4, placement.Highlight.Length);
        Assert.IsFalse(placement.Highlight[0]);
        Assert.IsTrue(placement.Highlight[1]);
        Assert.IsFalse(placement.Highlight[2]);
        Assert.IsTrue(placement.Highlight[3]);
    }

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
