#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Журнал применения и чёрный список версий: то, что переживает запуск и
// ориентирует следующий, когда файлы игры разложены наполовину.
public sealed class ReleaseJournalStoreTests
{
    private string _directory = null!;
    private string _path = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kern_journal_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, ReleaseJournal.FileName);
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
    public void Save_ThenLoad_ReturnsSameJournal()
    {
        var journal = new ReleaseJournal
        {
            Version = 9,
            Phase = ReleaseJournal.ApplyingPhase,
            Attempts = 2,
            Running = true,
            HelperRuns = 1,
            Steps = new List<ReleaseStep>
            {
                new() { Path = "Kern.exe", Kind = ReleaseStepKind.Replace, Size = 12, Sha256 = new string('a', 64) },
                new() { Path = "Kern_Data/res.assets", Kind = ReleaseStepKind.Remove },
            },
        };

        ReleaseJournalStore.Save(journal, _path);
        ReleaseJournal? loaded = ReleaseJournalStore.Load(_path);

        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Version, Is.EqualTo(9));
        Assert.That(loaded.Phase, Is.EqualTo(ReleaseJournal.ApplyingPhase));
        Assert.That(loaded.Attempts, Is.EqualTo(2));
        Assert.That(loaded.Running, Is.True);
        Assert.That(loaded.HelperRuns, Is.EqualTo(1));
        Assert.That(loaded.Steps.Count, Is.EqualTo(2));
        Assert.That(loaded.Steps[0].Path, Is.EqualTo("Kern.exe"));
        Assert.That(loaded.Steps[0].Kind, Is.EqualTo(ReleaseStepKind.Replace));
        Assert.That(loaded.Steps[0].Size, Is.EqualTo(12));
        Assert.That(loaded.Steps[1].Kind, Is.EqualTo(ReleaseStepKind.Remove));
    }

    [Test]
    public void Load_WithoutFile_IsNull()
    {
        Assert.That(ReleaseJournalStore.Load(_path), Is.Null);
    }

    [Test]
    public void Load_CorruptFile_IsNull_AndFileIsMovedAside()
    {
        File.WriteAllText(_path, "{ not json");

        ReleaseJournal? journal = ReleaseJournalStore.Load(_path);

        Assert.That(journal, Is.Null);
        Assert.That(File.Exists(_path), Is.False);
        Assert.That(File.Exists(_path + ".broken"), Is.True);
    }

    [TestCase(@"..\..\Windows\x.dll")]
    [TestCase("C:\\Windows\\x.dll")]
    [TestCase("Kern_Data/../../x.dll")]
    public void Load_PathOutsideGame_IsNull(string path)
    {
        ReleaseJournalStore.Save(new ReleaseJournal
        {
            Steps = new List<ReleaseStep> { new() { Path = path, Kind = ReleaseStepKind.Replace } },
        }, _path);

        Assert.That(ReleaseJournalStore.Load(_path), Is.Null);
    }

    [Test]
    public void Load_UnknownStepKind_IsNull()
    {
        File.WriteAllText(_path, "{\"Steps\":[{\"Path\":\"Kern.exe\",\"Kind\":7}]}");

        Assert.That(ReleaseJournalStore.Load(_path), Is.Null);
    }

    [Test]
    public void Save_Overwrites_AndLeavesNoTemporaryFile()
    {
        ReleaseJournalStore.Save(new ReleaseJournal { Version = 9 }, _path);

        ReleaseJournalStore.Save(new ReleaseJournal { Version = 10, Phase = ReleaseJournal.AppliedPhase }, _path);

        Assert.That(ReleaseJournalStore.Load(_path)!.Version, Is.EqualTo(10));
        Assert.That(Directory.GetFiles(_directory).Select(Path.GetFileName), Is.EqualTo(new[] { ReleaseJournal.FileName }));
    }

    [Test]
    public void Blocklist_AddContainsRemove()
    {
        string path = Path.Combine(_directory, ReleaseBlocklist.FileName);

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.False);
        ReleaseBlocklist.Add(path, 9);
        ReleaseBlocklist.Add(path, 9);
        ReleaseBlocklist.Add(path, 11);
        bool both = ReleaseBlocklist.Contains(path, 9) && ReleaseBlocklist.Contains(path, 11);
        ReleaseBlocklist.Remove(path, 9);

        Assert.That(both, Is.True);
        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.False);
        Assert.That(ReleaseBlocklist.Contains(path, 11), Is.True);
    }

    [Test]
    public void Blocklist_CorruptFile_ReadsAsEmpty()
    {
        string path = Path.Combine(_directory, ReleaseBlocklist.FileName);
        File.WriteAllText(path, "[oops");

        Assert.That(ReleaseBlocklist.Contains(path, 9), Is.False);
    }
}
