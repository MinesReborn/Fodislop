#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Kern.Update;
using MinesServer.Data;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Раскладка установки и хранилище версий: версии лежат рядом, переключение —
// запись указателя, новая версия доказывает, что запускается, прежде чем
// прежняя будет убрана.
public sealed class ReleaseStoreTests
{
    private const int Version = 9;

    private string _root = null!;
    private ReleaseStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "kern_store_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _store = new ReleaseStore(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Test]
    public void Resolve_OutsideVersionsDirectory_IsNull()
    {
        string build = Path.Combine(_root, "Build", "Windows");
        Directory.CreateDirectory(build);
        Directory.CreateDirectory(Path.Combine(build, "Kern_Data"));

        Assert.That(UpdateLayout.Resolve(build), Is.Null);
    }

    [Test]
    public void Resolve_VersionDirectory_ReturnsRootAndVersion()
    {
        string version = _store.VersionDirectory(Version);
        Directory.CreateDirectory(version);

        VersionedLayout layout = UpdateLayout.Resolve(version)!.Value;

        Assert.That(layout.Root, Is.EqualTo(_root));
        Assert.That(layout.Version, Is.EqualTo(Version));
    }

    [Test]
    public void TryParseVersion_PositiveInteger_IsVersion()
    {
        Assert.That(UpdateLayout.TryParseVersion("9", out int version), Is.True);
        Assert.That(version, Is.EqualTo(Version));
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("9a")]
    [TestCase(" 9 ")]
    [TestCase("")]
    [TestCase(null)]
    public void TryParseVersion_AnythingElse_IsNotVersion(string? text)
    {
        Assert.That(UpdateLayout.TryParseVersion(text, out _), Is.False);
    }

    [Test]
    public void Plan_ListsMissingAndMismatchedFilesOnly()
    {
        InstallDownloading(Version, ("Kern.exe", "exe"), ("Kern_Data/ok.dll", "ok"));
        File.WriteAllText(_store.StagedPath(Version, "Kern_Data/bad.dll"), "tampered");

        List<ClientReleaseFile> pending = _store.Plan(Manifest(("Kern.exe", "exe"), ("Kern_Data/ok.dll", "ok"), ("Kern_Data/bad.dll", "bad"), ("Kern_Data/absent.dll", "absent")));

        Assert.That(pending.Select(file => file.Path), Is.EqualTo(new[] { "Kern_Data/bad.dll", "Kern_Data/absent.dll" }));
        Assert.That(_store.PendingBytes(Version, pending), Is.EqualTo(3 + "absent".Length));
    }

    [Test]
    public void IsStagedCurrent_InstalledVersionCountsAsStaged()
    {
        Install(Version, ("Kern.exe", "exe"));

        Assert.That(_store.Plan(Manifest(("Kern.exe", "exe"))), Is.Empty);
    }

    [Test]
    public void Finalize_IncompleteDownload_Throws()
    {
        InstallDownloading(Version, ("Kern.exe", "exe"));

        Assert.Throws<ReleaseApplyException>(() => _store.Finalize(Version, Manifest(("Kern.exe", "exe"), ("Kern_Data/absent.dll", "absent"))));
        Assert.That(Directory.Exists(_store.VersionDirectory(Version)), Is.False);
        Assert.That(Directory.Exists(_store.DownloadingDirectory(Version)), Is.True);
    }

    [Test]
    public void Finalize_CompleteDownload_RenamesDownloadingDirectory()
    {
        InstallDownloading(Version, ("Kern.exe", "exe"), ("Kern_Data/ok.dll", "ok"));

        _store.Finalize(Version, Manifest(("Kern.exe", "exe"), ("Kern_Data/ok.dll", "ok")));

        Assert.That(_store.HasGame(Version), Is.True);
        Assert.That(Directory.Exists(_store.DownloadingDirectory(Version)), Is.False);
        Assert.That(File.Exists(Path.Combine(_store.VersionDirectory(Version), "Kern_Data", "ok.dll")), Is.True);
    }

    [Test]
    public void Finalize_AlreadyInstalled_KeepsVersionAndRemovesDownloading()
    {
        Install(Version, ("Kern.exe", "exe"));
        Directory.CreateDirectory(_store.DownloadingDirectory(Version));

        _store.Finalize(Version, Manifest(("Kern.exe", "exe")));

        Assert.That(_store.HasGame(Version), Is.True);
        Assert.That(Directory.Exists(_store.DownloadingDirectory(Version)), Is.False);
    }

    [Test]
    public void Finalize_InstalledCopyDamaged_ReplacedByDownload()
    {
        Install(Version, ("Kern.exe", "damaged"));
        InstallDownloading(Version, ("Kern.exe", "exe"));

        _store.Finalize(Version, Manifest(("Kern.exe", "exe")));

        Assert.That(File.ReadAllText(_store.GameExecutable(Version)), Is.EqualTo("exe"));
    }

    [Test]
    public void SwitchTo_ReplacesLauncherAndWritesPointers()
    {
        Install(8, ("Kern.exe", "old"));
        Install(Version, ("Kern.exe", "exe"), (UpdateLayout.LauncherFileName, "launcher 9"));
        File.WriteAllText(_store.LauncherPath, "launcher 8");
        _store.SwitchTo(8, 0);

        _store.SwitchTo(Version, 8);

        Assert.That(_store.ReadCurrent(), Is.EqualTo(Version));
        Assert.That(_store.ReadPrevious(), Is.EqualTo(8));
        Assert.That(File.ReadAllText(_store.LauncherPath), Is.EqualTo("launcher 9"));
        UpdateState state = _store.LoadState()!;
        Assert.That(state.Unconfirmed, Is.EqualTo(Version));
        Assert.That(state.Attempts, Is.Zero);
        Assert.That(state.Running, Is.False);
    }

    [Test]
    public void SwitchTo_WithoutPrevious_ClearsPrevious()
    {
        Install(Version, ("Kern.exe", "exe"));
        File.WriteAllText(_store.PreviousPath, "8");

        _store.SwitchTo(Version, 0);

        Assert.That(_store.ReadPrevious(), Is.Zero);
    }

    [Test]
    public void SwitchTo_MissingVersion_ThrowsAndKeepsCurrent()
    {
        Install(Version, ("Kern.exe", "exe"));
        File.WriteAllText(_store.CurrentPath, "8");

        Assert.Throws<ReleaseApplyException>(() => _store.SwitchTo(10, 8));

        Assert.That(_store.ReadCurrent(), Is.EqualTo(8));
        Assert.That(_store.LoadState(), Is.Null);
    }

    [Test]
    public void BeginLaunch_UnconfirmedVersion_RaisesRunning()
    {
        SwitchedTo(Version, from: 8);

        int started = _store.BeginLaunch();

        Assert.That(started, Is.EqualTo(Version));
        UpdateState state = _store.LoadState()!;
        Assert.That(state.Running, Is.True);
        Assert.That(state.Attempts, Is.Zero);
    }

    [Test]
    public void BeginLaunch_AfterCrash_CountsAttempt()
    {
        SwitchedTo(Version, from: 8);
        UpdateState state = _store.LoadState()!;
        state.Running = true;
        _store.SaveState(state);

        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));

        state = _store.LoadState()!;
        Assert.That(state.Attempts, Is.EqualTo(1));
        Assert.That(state.Running, Is.True);
    }

    [Test]
    public void BeginLaunch_AfterCleanExit_DoesNotCountAttempt()
    {
        SwitchedTo(Version, from: 8);

        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));
        UpdateState state = _store.LoadState()!;
        state.Running = false;
        _store.SaveState(state);
        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));

        state = _store.LoadState()!;
        Assert.That(state.Attempts, Is.Zero);
        Assert.That(state.Running, Is.True);
    }

    [Test]
    public void BeginLaunch_ThreeCrashes_RollsBackToPrevious()
    {
        SwitchedTo(Version, from: 8);
        _store.SaveState(new UpdateState { Unconfirmed = Version, Attempts = ReleaseStore.MaxFailedAttempts - 1, Running = true });

        int started = _store.BeginLaunch();

        Assert.That(started, Is.EqualTo(8));
        Assert.That(_store.ReadCurrent(), Is.EqualTo(8));
        Assert.That(_store.ReadPrevious(), Is.Zero);
        Assert.That(_store.LoadState(), Is.Null);
        Assert.That(ReleaseBlocklist.Contains(_store.BlocklistPath, Version), Is.True);
        Assert.That(Directory.Exists(_store.VersionDirectory(Version)), Is.False);
        Assert.That(_store.HasGame(8), Is.True);
    }

    [Test]
    public void BeginLaunch_ThreeCrashesWithoutPrevious_StaysOnVersionAndBlocklists()
    {
        SwitchedTo(Version, from: 0);
        _store.SaveState(new UpdateState { Unconfirmed = Version, Attempts = ReleaseStore.MaxFailedAttempts, Running = true });

        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));

        Assert.That(_store.ReadCurrent(), Is.EqualTo(Version));
        Assert.That(_store.LoadState(), Is.Null);
        Assert.That(ReleaseBlocklist.Contains(_store.BlocklistPath, Version), Is.True);
        Assert.That(_store.HasGame(Version), Is.True);
    }

    [Test]
    public void BeginLaunch_ConfirmedVersion_DoesNotTouchState()
    {
        SwitchedTo(Version, from: 8);
        _store.Confirm(Version);

        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));
        Assert.That(_store.LoadState(), Is.Null);
    }

    [Test]
    public void BeginLaunch_CurrentMissing_FallsBackToPreviousThenHighest()
    {
        Install(7, ("Kern.exe", "7"));
        Install(8, ("Kern.exe", "8"));
        Install(Version, ("Kern.exe", "9"));
        File.WriteAllText(_store.CurrentPath, "10");
        Assert.That(_store.BeginLaunch(), Is.EqualTo(Version));

        File.WriteAllText(_store.PreviousPath, "7");
        Assert.That(_store.BeginLaunch(), Is.EqualTo(7));
    }

    [Test]
    public void BeginLaunch_NothingInstalled_ReturnsZero()
    {
        Assert.That(_store.BeginLaunch(), Is.Zero);
        Assert.That(LauncherLogic.Plan(_root, new[] { "-logFile", "x.log" }, _ => { }, _ => { }), Is.Null);
    }

    [Test]
    public void Confirm_RemovesOtherVersions_KeepsDownloadedOne()
    {
        Install(7, ("Kern.exe", "7"));
        Install(8, ("Kern.exe", "8"));
        Install(Version, ("Kern.exe", "9"));
        Install(10, ("Kern.exe", "10"));
        SwitchedTo(Version, from: 8);

        _store.Confirm(Version, keepVersion: 10);

        Assert.That(_store.LoadState(), Is.Null);
        Assert.That(_store.ReadPrevious(), Is.Zero);
        Assert.That(_store.InstalledVersions(), Is.EqualTo(new[] { Version, 10 }));
    }

    [Test]
    public void Sweep_RemovesOlderUnreferenced_KeepsPreviousNewerAndNewerDownload()
    {
        Install(6, ("Kern.exe", "6"));
        Install(7, ("Kern.exe", "7"));
        Install(8, ("Kern.exe", "8"));
        Install(Version, ("Kern.exe", "9"));
        Directory.CreateDirectory(_store.DownloadingDirectory(10));
        Directory.CreateDirectory(_store.DownloadingDirectory(6));
        File.WriteAllText(_store.CurrentPath, "8");
        File.WriteAllText(_store.PreviousPath, "7");

        _store.Sweep(8);

        Assert.That(Directory.Exists(_store.VersionDirectory(6)), Is.False, "старшая и не указана никем");
        Assert.That(Directory.Exists(_store.DownloadingDirectory(6)), Is.False, "чужая старая загрузка");
        Assert.That(Directory.Exists(_store.VersionDirectory(7)), Is.True, "previous");
        Assert.That(Directory.Exists(_store.VersionDirectory(8)), Is.True, "current");
        Assert.That(Directory.Exists(_store.VersionDirectory(Version)), Is.True, "скачанный релиз ждёт переключения");
        Assert.That(Directory.Exists(_store.DownloadingDirectory(10)), Is.True, "продолжат с места");
    }

    [Test]
    public void DeleteOtherDownloading_KeepsTargetDownload()
    {
        Directory.CreateDirectory(_store.DownloadingDirectory(Version));
        Directory.CreateDirectory(_store.DownloadingDirectory(10));

        _store.DeleteOtherDownloading(Version);

        Assert.That(Directory.Exists(_store.DownloadingDirectory(Version)), Is.True);
        Assert.That(Directory.Exists(_store.DownloadingDirectory(10)), Is.False);
    }

    [Test]
    public void ReadCurrent_CorruptOrMissing_IsZero()
    {
        Assert.That(_store.ReadCurrent(), Is.Zero);

        File.WriteAllText(_store.CurrentPath, "dev");

        Assert.That(_store.ReadCurrent(), Is.Zero);
    }

    private void SwitchedTo(int version, int from)
    {
        if (from > 0)
        {
            Install(from, ("Kern.exe", "old"));
        }

        Install(version, ("Kern.exe", "exe"));
        _store.SwitchTo(version, from);
    }

    private void Install(int version, params (string Path, string Text)[] files) =>
        WriteFiles(_store.VersionDirectory(version), files);

    private void InstallDownloading(int version, params (string Path, string Text)[] files) =>
        WriteFiles(_store.DownloadingDirectory(version), files);

    private void WriteFiles(string directory, (string Path, string Text)[] files)
    {
        foreach ((string path, string text) in files)
        {
            string target = Path.Combine(directory, ReleaseFiles.ToLocalPath(path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
        }
    }

    private static ClientReleaseManifest Manifest(params (string Path, string Text)[] files)
    {
        var manifest = new ClientReleaseManifest { Version = Version, Platform = ClientReleasePlatform.WindowsX64, Files = new List<ClientReleaseFile>() };
        foreach ((string path, string text) in files)
        {
            manifest.Files.Add(new ClientReleaseFile { Path = path, Size = text.Length, Sha256 = Hash(text) });
        }

        return manifest;
    }

    private static string Hash(string text)
    {
        using SHA256 sha256 = SHA256.Create();
        return ClientReleaseManifestCodec.ToHexLower(sha256.ComputeHash(Encoding.UTF8.GetBytes(text)));
    }
}
