#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kern.Update;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Применение релиза — на временной папке: план по манифесту, список
// перемещений для помощника, продолжение после обрыва и откат. Сами
// перемещения выполняет тест так же, как их сделал бы сценарий.
public sealed class ReleaseInstallerTests
{
    private const int Version = 9;

    private string _game = null!;
    private ReleaseInstaller _installer = null!;

    [SetUp]
    public void SetUp()
    {
        _game = Path.Combine(Path.GetTempPath(), "kern_release_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_game);
        _installer = new ReleaseInstaller(_game, "Kern_Data");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_game))
        {
            Directory.Delete(_game, recursive: true);
        }
    }

    [Test]
    public void Plan_ReplaceChanged_AddMissing_RemoveStale_LeavePlayerData()
    {
        Put("Kern.exe", "exe one");
        Put("Kern_Data/Managed/a.dll", "same");
        Put("Kern_Data/res.assets", "stale");
        Put("MonoBleedingEdge/EmbedRuntime/mono.dll", "same");
        Put("Config/client_config.json", "{}");
        Put("world.map", "map");
        Put("programmator.json", "{}");
        ClientReleaseManifest manifest = Manifest(
            ("Kern.exe", "exe two"),
            ("Kern_Data/Managed/a.dll", "same"),
            ("Kern_Data/Managed/new.dll", "new"));

        List<ReleaseStep> plan = _installer.Plan(manifest);

        Assert.That(plan.Select(step => (step.Path, step.Kind, step.Size, step.Sha256)), Is.EquivalentTo(new[]
        {
            ("Kern.exe", ReleaseStepKind.Replace, 7L, HashOf("exe two")),
            ("Kern_Data/Managed/new.dll", ReleaseStepKind.Add, 3L, HashOf("new")),
            ("Kern_Data/res.assets", ReleaseStepKind.Remove, 0L, string.Empty),
            ("MonoBleedingEdge/EmbedRuntime/mono.dll", ReleaseStepKind.Remove, 0L, string.Empty),
        }));
    }

    [Test]
    public void Plan_StaleWithExistingBackup_IsLeftToItsJournal()
    {
        Put("Kern_Data/res.assets", "stale");
        Put("Kern_Data/res.assets.old", "older");

        List<ReleaseStep> plan = _installer.Plan(Manifest());

        Assert.That(plan, Is.Empty);
    }

    [Test]
    public void Begin_WritesJournal_AndPutsRemovalsLast()
    {
        Stage(Version, "Kern.exe", "exe two");
        Put("Kern_Data/res.assets", "stale");
        var steps = new List<ReleaseStep>
        {
            new() { Path = "Kern_Data/res.assets", Kind = ReleaseStepKind.Remove },
            Replace("Kern.exe"),
        };

        ReleaseJournal journal = _installer.Begin(Version, steps);

        Assert.That(journal.Steps.Select(step => step.Path), Is.EqualTo(new[] { "Kern.exe", "Kern_Data/res.assets" }));
        Assert.That(_installer.LoadJournal()!.Steps.Select(step => step.Path), Is.EqualTo(new[] { "Kern.exe", "Kern_Data/res.assets" }));
    }

    [Test]
    public void FreshApply_BackupsAndInstalls_RemovesStale()
    {
        Put("Kern.exe", "exe one");
        Put("Kern_Data/res.assets", "stale");
        Stage(Version, "Kern.exe", "exe two");
        Stage(Version, "Kern_Data/Managed/new.dll", "new");
        ReleaseJournal journal = _installer.Begin(Version, new List<ReleaseStep>
        {
            Replace("Kern.exe"),
            new() { Path = "Kern_Data/Managed/new.dll", Kind = ReleaseStepKind.Add, Size = 3, Sha256 = HashOf("new") },
            new() { Path = "Kern_Data/res.assets", Kind = ReleaseStepKind.Remove },
        });

        List<ReleaseMove> moves = _installer.PendingApplyMoves(journal, verifyInstalled: false, out bool broken);

        Assert.That(broken, Is.False);
        Assert.That(moves, Is.EqualTo(new[]
        {
            Move(Target("Kern.exe"), Target("Kern.exe.old")),
            Move(Staged("Kern.exe"), Target("Kern.exe")),
            Move(Staged("Kern_Data/Managed/new.dll"), Target("Kern_Data/Managed/new.dll")),
            Move(Target("Kern_Data/res.assets"), Target("Kern_Data/res.assets.old")),
        }));
    }

    [Test]
    public void AfterHelper_NothingPending_ThenRollbackRestoresOriginals()
    {
        ReleaseJournal journal = FreshJournal(out List<ReleaseMove> apply);
        Apply(apply);

        List<ReleaseMove> left = _installer.PendingApplyMoves(journal, verifyInstalled: true, out bool broken);

        Assert.That(broken, Is.False);
        Assert.That(left, Is.Empty);
        Assert.That(File.ReadAllText(Target("Kern.exe")), Is.EqualTo("exe two"));
        Assert.That(File.Exists(Target("Kern_Data/Managed/new.dll")), Is.True);
        Assert.That(File.Exists(Target("Kern_Data/res.assets")), Is.False);

        List<ReleaseMove> rollback = _installer.PendingRollbackMoves(journal);
        Assert.That(rollback, Is.EqualTo(new[]
        {
            Move(Target("Kern.exe"), Trash(0, "Kern.exe")),
            Move(Target("Kern.exe.old"), Target("Kern.exe")),
            Move(Target("Kern_Data/Managed/new.dll"), Trash(1, "new.dll")),
            Move(Target("Kern_Data/res.assets.old"), Target("Kern_Data/res.assets")),
        }));

        Apply(rollback);

        Assert.That(File.ReadAllText(Target("Kern.exe")), Is.EqualTo("exe one"));
        Assert.That(File.Exists(Target("Kern_Data/Managed/new.dll")), Is.False);
        Assert.That(File.ReadAllText(Target("Kern_Data/res.assets")), Is.EqualTo("stale"));
        Assert.That(Directory.GetFiles(_game, "*.old", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void InterruptedAfterBackup_NeedsOnlyInstallForThatFile()
    {
        ReleaseJournal journal = FreshJournal(out List<ReleaseMove> apply);
        Apply(apply.Take(1).ToList());

        List<ReleaseMove> pending = _installer.PendingApplyMoves(journal, verifyInstalled: true, out bool broken);

        Assert.That(broken, Is.False);
        Assert.That(pending, Is.EqualTo(apply.Skip(1)));
    }

    [Test]
    public void InterruptedBeforeAnything_NeedsEverything()
    {
        ReleaseJournal journal = FreshJournal(out List<ReleaseMove> apply);

        List<ReleaseMove> pending = _installer.PendingApplyMoves(journal, verifyInstalled: true, out bool broken);

        Assert.That(broken, Is.False);
        Assert.That(pending, Is.EqualTo(apply));
    }

    [Test]
    public void LostStagedFile_IsBroken()
    {
        ReleaseJournal journal = FreshJournal(out _);
        File.Delete(Staged("Kern.exe"));

        _installer.PendingApplyMoves(journal, verifyInstalled: true, out bool broken);

        Assert.That(broken, Is.True);
    }

    [Test]
    public void RollbackOnUntouchedInstall_ChangesNothing()
    {
        ReleaseJournal journal = FreshJournal(out _);

        List<ReleaseMove> rollback = _installer.PendingRollbackMoves(journal);

        Assert.That(rollback, Is.Empty);
    }

    [Test]
    public void Confirm_RemovesBackupsJournalAndStaging()
    {
        ReleaseJournal journal = FreshJournal(out List<ReleaseMove> apply);
        Apply(apply);

        bool clean = _installer.Confirm(journal);

        Assert.That(clean, Is.True);
        Assert.That(Directory.GetFiles(_game, "*.old", SearchOption.AllDirectories), Is.Empty);
        Assert.That(_installer.LoadJournal(), Is.Null);
        Assert.That(Directory.Exists(_installer.StagingDirectory(Version)), Is.False);
        Assert.That(File.ReadAllText(Target("Kern.exe")), Is.EqualTo("exe two"));
    }

    [Test]
    public void FinishRollback_BlocksVersion()
    {
        ReleaseJournal journal = FreshJournal(out _);

        _installer.FinishRollback(journal);

        Assert.That(_installer.LoadJournal(), Is.Null);
        Assert.That(ReleaseBlocklist.Contains(_installer.BlocklistPath, Version), Is.True);
    }

    [Test]
    public void SweepWithoutJournal_RemovesStrayBackupsAndOldStaging()
    {
        Put("Kern.exe.old", "old exe");
        Put("Kern_Data/res.assets.old", "old res");
        Put("_update/8/files/a.dll", "eight");
        Put("_update/9/files/a.dll", "nine");

        _installer.Sweep(8);

        Assert.That(File.Exists(Target("Kern.exe.old")), Is.False);
        Assert.That(File.Exists(Target("Kern_Data/res.assets.old")), Is.False);
        Assert.That(Directory.Exists(_installer.StagingDirectory(8)), Is.False);
        Assert.That(Directory.Exists(_installer.StagingDirectory(9)), Is.True);
    }

    [Test]
    public void SweepWithJournal_KeepsBackups()
    {
        Put("Kern.exe.old", "old exe");
        FreshJournal(out _);

        _installer.Sweep(Version);

        Assert.That(File.Exists(Target("Kern.exe.old")), Is.True);
    }

    [Test]
    public void StagedFile_IsCheckedByHash()
    {
        Stage(Version, "Kern.exe", "exe two");
        ReleaseStep step = Replace("Kern.exe");

        bool intact = _installer.IsStagedCurrent(Version, step);
        File.WriteAllText(Staged("Kern.exe"), "exe twO");
        bool damaged = _installer.IsStagedCurrent(Version, step);

        Assert.That((intact, damaged), Is.EqualTo((true, false)));
    }

    [Test]
    public void PendingBytes_CountsOnlyFilesToDownload()
    {
        Stage(Version, "Kern.exe", "exe two");
        List<ReleaseStep> steps = new()
        {
            Replace("Kern.exe"),
            new() { Path = "Kern_Data/Managed/new.dll", Kind = ReleaseStepKind.Add, Size = 10, Sha256 = HashOf("0123456789") },
            new() { Path = "Kern_Data/res.assets", Kind = ReleaseStepKind.Remove },
        };

        Assert.That(_installer.PendingBytes(Version, steps), Is.EqualTo(10));
    }

    [Test]
    public void IsWritable_OnReadOnlyFolder()
    {
        Assert.That(_installer.IsWritable(), Is.True);
        Assert.That(File.Exists(Path.Combine(_installer.RootDirectory, ".write-probe")), Is.False);
    }

    private ReleaseJournal FreshJournal(out List<ReleaseMove> apply)
    {
        Put("Kern.exe", "exe one");
        Put("Kern_Data/res.assets", "stale");
        Stage(Version, "Kern.exe", "exe two");
        Stage(Version, "Kern_Data/Managed/new.dll", "new");
        ReleaseJournal journal = _installer.Begin(Version, new List<ReleaseStep>
        {
            Replace("Kern.exe"),
            new() { Path = "Kern_Data/Managed/new.dll", Kind = ReleaseStepKind.Add, Size = 3, Sha256 = HashOf("new") },
            new() { Path = "Kern_Data/res.assets", Kind = ReleaseStepKind.Remove },
        });
        apply = _installer.PendingApplyMoves(journal, verifyInstalled: false, out bool broken);
        Assert.That(broken, Is.False, "Freshly written journal must be applicable.");
        return journal;
    }

    private ReleaseStep Replace(string path) => new()
    {
        Path = path,
        Kind = ReleaseStepKind.Replace,
        Size = new FileInfo(Staged(path)).Length,
        Sha256 = ClientReleaseManifestCodec.ComputeSha256Hex(Staged(path)),
    };

    private static ClientReleaseManifest Manifest(params (string Path, string Content)[] files) => new()
    {
        Version = Version,
        Platform = ClientReleasePlatform.WindowsX64,
        Files = files.Select(file => new ClientReleaseFile
        {
            Path = file.Path,
            Size = file.Content.Length,
            Sha256 = HashOf(file.Content),
        }).ToList(),
    };

    private static string HashOf(string content)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, content);
            return ClientReleaseManifestCodec.ComputeSha256Hex(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private string Target(string relativePath) => _installer.TargetPath(relativePath);

    private string Staged(string relativePath) => _installer.StagedPath(Version, relativePath);

    private string Trash(int index, string relativePath) =>
        Path.Combine(_installer.RootDirectory, ReleaseInstaller.TrashDirectoryName, index + "_" + Path.GetFileName(relativePath));

    private static ReleaseMove Move(string from, string to) => new(from, to);

    private void Put(string relativePath, string content)
    {
        string path = Target(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Stage(int version, string relativePath, string content)
    {
        string path = _installer.StagedPath(version, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Apply(List<ReleaseMove> moves)
    {
        ReleaseInstaller.PrepareDirectories(moves);
        foreach (ReleaseMove move in moves)
        {
            File.Move(move.From, move.To);
        }
    }
}
