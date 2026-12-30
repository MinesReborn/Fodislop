#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Перезапуск через лаунчер: аргументы, которые клиент передаёт лаунчеру, и
// решение лаунчера — какую версию открыть.
public sealed class LauncherStartTests
{
    private string _root = null!;
    private List<int> _waited = null!;
    private List<string> _log = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "kern_launcher_" + Guid.NewGuid().ToString("N"));
        _waited = new List<int>();
        _log = new List<string>();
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
    public void BuildArguments_WaitPidThenGameArguments()
    {
        string arguments = LauncherStart.BuildArguments(4242, new[] { "-logFile", @"C:\Games\Kern log.txt" });

        Assert.That(arguments, Is.EqualTo("\"--wait\" \"4242\" \"-logFile\" \"C:\\Games\\Kern log.txt\""));
    }

    [Test]
    public void SplitArguments_SeparatesWaitFromGame()
    {
        (int waitProcessId, IReadOnlyList<string> game) = LauncherLogic.SplitArguments(
            new[] { "--wait", "777", "-logFile", "k.log", "--wait", "888" });

        Assert.That(waitProcessId, Is.EqualTo(777));
        Assert.That(game, Is.EqualTo(new[] { "-logFile", "k.log", "--wait", "888" }));
    }

    [TestCase("--wait")]
    [TestCase("--wait", "abc")]
    [TestCase("--wait", "0")]
    [TestCase("--wait", "-5")]
    public void SplitArguments_BrokenWait_StaysWithGame(params string[] arguments)
    {
        (int waitProcessId, IReadOnlyList<string> game) = LauncherLogic.SplitArguments(arguments);

        Assert.That(waitProcessId, Is.Zero);
        Assert.That(game, Is.EqualTo(arguments));
    }

    [Test]
    public void Plan_WaitsBeforeDeciding_AndStartsCurrentVersion()
    {
        var store = new ReleaseStore(_root);
        Install(8);
        Install(9);
        store.SwitchTo(9, 8);
        var order = new List<string>();

        Launch? launch = LauncherLogic.Plan(
            _root,
            new[] { "--wait", "777", "-logFile", "k.log" },
            pid =>
            {
                order.Add("wait");
                Assert.That(store.LoadState()!.Running, Is.False, "пока клиент не вышел, запуск ещё не начался");
                _waited.Add(pid);
            },
            _ => order.Add("log"));

        Assert.That(_waited, Is.EqualTo(new[] { 777 }));
        Assert.That(order, Is.EqualTo(new[] { "wait" }));
        Assert.That(launch!.Value.FileName, Is.EqualTo(store.GameExecutable(9)));
        Assert.That(launch.Value.Arguments, Is.EqualTo("\"-logFile\" \"k.log\""));
        Assert.That(store.LoadState()!.Running, Is.True);
    }

    [Test]
    public void Plan_CurrentMissing_StartsHighestInstalled()
    {
        var store = new ReleaseStore(_root);
        Install(8);
        Install(9);

        Launch? launch = LauncherLogic.Plan(_root, Array.Empty<string>(), _ => { }, _log.Add);

        Assert.That(launch!.Value.FileName, Is.EqualTo(store.GameExecutable(9)));
        Assert.That(_log, Has.Some.Contains("current").And.Contains("9"));
    }

    [Test]
    public void Plan_NothingInstalled_IsNullAndLogs()
    {
        Launch? launch = LauncherLogic.Plan(_root, Array.Empty<string>(), _ => { }, _log.Add);

        Assert.That(launch, Is.Null);
        Assert.That(_log, Has.Count.EqualTo(1));
    }

    private void Install(int version)
    {
        string directory = new ReleaseStore(_root).VersionDirectory(version);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, ReleaseStore.GameExecutableName), version.ToString());
    }
}
