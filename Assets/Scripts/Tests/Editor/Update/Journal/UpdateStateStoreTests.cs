#nullable enable

using System;
using System.IO;
using System.Linq;
using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

// То, что переживает запуск и ориентирует следующий: состояние неподтверждённой
// версии и блок-лист сбоев. Оба читает лаунчер без библиотек — формат текстовый.
public sealed class UpdateStateStoreTests
{
    private string _directory = null!;
    private string _path = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kern_state_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, UpdateState.FileName);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Test]
    public void Save_ThenLoad_ReturnsSameState()
    {
        UpdateStateStore.Save(new UpdateState { Unconfirmed = 9, Attempts = 2, Running = true }, _path);

        UpdateState state = UpdateStateStore.Load(_path)!;

        Assert.That(state.Unconfirmed, Is.EqualTo(9));
        Assert.That(state.Attempts, Is.EqualTo(2));
        Assert.That(state.Running, Is.True);
    }

    [Test]
    public void Load_Missing_IsNull()
    {
        Assert.That(UpdateStateStore.Load(_path), Is.Null);
    }

    [Test]
    public void Save_LeavesOnlyStateFile()
    {
        UpdateStateStore.Save(new UpdateState { Unconfirmed = 9 }, _path);

        Assert.That(Directory.GetFiles(_directory).Select(Path.GetFileName), Is.EqualTo(new[] { UpdateState.FileName }));
    }

    [Test]
    public void Load_UnknownField_IsIgnored()
    {
        File.WriteAllText(_path, "Unconfirmed=9\nAttempts=1\nRunning=false\nFuture=whatever\n");

        UpdateState state = UpdateStateStore.Load(_path)!;

        Assert.That(state.Unconfirmed, Is.EqualTo(9));
        Assert.That(state.Attempts, Is.EqualTo(1));
        Assert.That(state.Running, Is.False);
    }

    [TestCase("Unconfirmed=9\nAttempts=-1\n")]
    [TestCase("Unconfirmed=девять\n")]
    [TestCase("Unconfirmed=9\nRunning=maybe\n")]
    [TestCase("без знака равенства\n")]
    [TestCase("")]
    public void Load_Nonsense_IsNullAndMovedAside(string text)
    {
        File.WriteAllText(_path, text);

        Assert.That(UpdateStateStore.Load(_path), Is.Null);
        Assert.That(File.Exists(_path), Is.False);
        Assert.That(File.Exists(_path + ".broken"), Is.True);
    }

    [Test]
    public void Delete_RemovesState()
    {
        UpdateStateStore.Save(new UpdateState { Unconfirmed = 9 }, _path);

        UpdateStateStore.Delete(_path);

        Assert.That(UpdateStateStore.Load(_path), Is.Null);
    }

    [Test]
    public void Blocklist_AddContainsRemove()
    {
        string path = Path.Combine(_directory, ReleaseBlocklist.FileName);

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.False);

        ReleaseBlocklist.Add(path, 9);
        ReleaseBlocklist.Add(path, 9);
        ReleaseBlocklist.Add(path, 10);

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.True);
        Assert.That(ReleaseBlocklist.Contains(path, 10), Is.True);
        Assert.That(ReleaseBlocklist.Contains(path, 8), Is.False);

        ReleaseBlocklist.Remove(path, 9);

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.False);
        Assert.That(ReleaseBlocklist.Contains(path, 10), Is.True);
    }

    [Test]
    public void Blocklist_CorruptLines_AreSkipped()
    {
        string path = Path.Combine(_directory, ReleaseBlocklist.FileName);
        File.WriteAllText(path, "9\n\nbroken\n-3\n10\n");

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.True);
        Assert.That(ReleaseBlocklist.Contains(path, 10), Is.True);
        Assert.That(ReleaseBlocklist.Contains(path, 3), Is.False);
    }
}
