#nullable enable

using System;
using Kern.Networking.Dummy;
using Kern.World.Streaming;
using NUnit.Framework;
using UnityEngine;

namespace Kern.Tests.Networking;

// Что клиент уже получил — по клеткам: переезд круга и повторный заказ стоят
// только на новом, а чанк, о котором клиент не слышал, помечается один раз.
[TestFixture]
public sealed class DummyClientResidencyTests
{
    private const int Chunk = 32;
    private const int HeightChunks = 16;
    private static readonly RectInt World = new(0, 0, Chunk * HeightChunks, Chunk * HeightChunks);
    private static readonly RectInt FirstHalf = new(32, 32, 32, 16);
    private static readonly RectInt SecondHalf = new(32, 48, 32, 16);

    private readonly uint[] _fresh = new uint[Chunk];
    private readonly uint[] _delivered = new uint[Chunk];
    private readonly uint[] _sent = new uint[Chunk];

    [Test]
    public void NeedsSync_UntilThePlayerLeavesTheSyncStep()
    {
        var residency = new DummyClientResidency();

        Assert.That(residency.NeedsSync(100, 100), Is.True, "круга ещё не было");

        residency.CompleteSync(100, 100);

        Assert.That(residency.NeedsSync(107, 100), Is.False);
        Assert.That(residency.NeedsSync(100, 106), Is.False);
        Assert.That(residency.NeedsSync(105, 105), Is.False, "наискось: 50 < 64");
        Assert.That(residency.NeedsSync(108, 100), Is.True, "ровно шаг");
        Assert.That(residency.NeedsSync(106, 106), Is.True, "наискось: 72 ≥ 64");
        Assert.That(residency.SyncCenter, Is.EqualTo(new Vector2Int(100, 100)));
    }

    [Test]
    public void Clear_ForgesTheCircleAndEveryChunk()
    {
        var residency = new DummyClientResidency();
        residency.CompleteSync(100, 100);
        residency.TryBeginChunk(1, 1, Chunk, HeightChunks, World, At(64, 64), _fresh, _delivered);
        Assert.That(residency.ChunkCount, Is.EqualTo(1));

        residency.Clear();

        Assert.That(residency.HasSynced, Is.False);
        Assert.That(residency.NeedsSync(100, 100), Is.True);
        Assert.That(residency.ChunkCount, Is.Zero);
    }

    [Test]
    public void TryBeginChunk_GivesTheCellsOfCircleAndRegion_UntilTheyAreConsidered()
    {
        var residency = new DummyClientResidency();
        WorldLoadCircle circle = At(64, 64);

        bool fresh = residency.TryBeginChunk(1, 1, Chunk, HeightChunks, World, circle, _fresh, _delivered);

        Assert.That(fresh, Is.True, "чанк 32..63 целиком в круге радиуса 64 вокруг (64, 64)");
        Assert.That(_fresh, Is.All.EqualTo(uint.MaxValue));
        Assert.That(_delivered, Is.All.EqualTo(0u), "ещё ничего не отправлено");

        residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent);

        Assert.That(
            residency.TryBeginChunk(1, 1, Chunk, HeightChunks, World, circle, _fresh, _delivered),
            Is.False,
            "всё оценено");
    }

    // Круг — по отрезкам строк, область — прямоугольником: в чанк попадает их
    // пересечение.
    [Test]
    public void TryBeginChunk_ClipsToTheCircleAndTheRegion()
    {
        var residency = new DummyClientResidency();
        var region = new RectInt(20, 20, 20, 20);

        bool fresh = residency.TryBeginChunk(0, 0, Chunk, HeightChunks, region, At(64, 64), _fresh, _delivered);

        Assert.That(fresh, Is.True);
        for (int row = 0; row < Chunk; row++)
        {
            // Строки 20–31: круг на каждой шире столбцов 20–31 области.
            Assert.That(_fresh[row], Is.EqualTo(row < 20 ? 0u : 0xFFF00000u), $"строка {row}");
        }
    }

    [Test]
    public void CommitChunk_MarkerOnce_UntilRealDataArrives()
    {
        var residency = new DummyClientResidency();

        Assert.That(
            residency.TryBeginChunk(1, 1, Chunk, HeightChunks, FirstHalf, At(64, 64), _fresh, _delivered),
            Is.True);
        Assert.That(
            residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent),
            Is.True,
            "клиент о чанке не слышал — маркер");

        Assert.That(
            residency.TryBeginChunk(1, 1, Chunk, HeightChunks, SecondHalf, At(64, 64), _fresh, _delivered),
            Is.True,
            "вторая половина чанка");
        Assert.That(_fresh[15], Is.Zero, "первая половина уже оценена");
        Assert.That(_fresh[16], Is.EqualTo(uint.MaxValue));
        Assert.That(
            residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent),
            Is.False,
            "маркер уже был");
    }

    [Test]
    public void CommitChunk_NoMarkerOnceAnyCellWasDelivered()
    {
        var residency = new DummyClientResidency();
        residency.TryBeginChunk(1, 1, Chunk, HeightChunks, FirstHalf, At(64, 64), _fresh, _delivered);
        _sent[0] = 1u;

        Assert.That(
            residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent),
            Is.False,
            "реальные данные ушли — маркер не нужен");

        Array.Clear(_sent, 0, _sent.Length);
        residency.TryBeginChunk(1, 1, Chunk, HeightChunks, SecondHalf, At(64, 64), _fresh, _delivered);

        Assert.That(_delivered[0], Is.EqualTo(1u), "отправленное помнится");
        Assert.That(
            residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent),
            Is.False,
            "клиент уже слышал о чанке");
    }

    // Клетка мира изменилась: чёрное в области отправки оценивается заново,
    // отправленное не повторяется, а за пределами области ничего не трогается.
    [Test]
    public void TryBeginChunk_ReconsiderDark_ReturnsTheDarkCellsOfTheRegion()
    {
        var residency = new DummyClientResidency();
        residency.TryBeginChunk(1, 1, Chunk, HeightChunks, World, At(64, 64), _fresh, _delivered);
        _sent[0] = 1u;
        residency.CommitChunk(1, 1, Chunk, HeightChunks, _fresh, _sent);
        Array.Clear(_sent, 0, _sent.Length);
        var region = new RectInt(32, 32, Chunk, 2);

        Assert.That(
            residency.TryBeginChunk(1, 1, Chunk, HeightChunks, region, At(64, 64), _fresh, _delivered),
            Is.False,
            "без переоценки всё оценено");
        bool fresh = residency.TryBeginChunk(
            1, 1, Chunk, HeightChunks, region, At(64, 64), _fresh, _delivered, reconsiderDark: true);

        Assert.That(fresh, Is.True, "чёрные строки вернулись на переоценку");
        Assert.That(_fresh[0], Is.EqualTo(uint.MaxValue & ~1u), "отправленный бит не повторяется");
        Assert.That(_fresh[1], Is.EqualTo(uint.MaxValue));
        Assert.That(_fresh[2], Is.Zero, "за пределами области");
        Assert.That(_delivered[0], Is.EqualTo(1u), "отправленное помнится");
    }

    [Test]
    public void RetainAround_DropsChunksFarFromTheCircle()
    {
        var residency = new DummyClientResidency();
        residency.TryBeginChunk(1, 1, Chunk, HeightChunks, World, At(64, 64), _fresh, _delivered);
        residency.TryBeginChunk(4, 4, Chunk, HeightChunks, World, At(64, 64), _fresh, _delivered);
        residency.TryBeginChunk(5, 5, Chunk, HeightChunks, World, At(64, 64), _fresh, _delivered);
        Assert.That(residency.ChunkCount, Is.EqualTo(3));

        residency.RetainAround(At(64, 64), Chunk, HeightChunks);

        Assert.That(residency.ChunkCount, Is.EqualTo(2), "запас в чанк остаётся: туда круг вернётся на ближайших переездах");

        residency.RetainAround(At(600, 600), Chunk, HeightChunks);

        Assert.That(residency.ChunkCount, Is.Zero);
    }

    private static WorldLoadCircle At(int x, int y) => new(new Vector2Int(x, y), WorldLoadPolicy.RadiusCells);
}
