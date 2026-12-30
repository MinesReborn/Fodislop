#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

// Сценарий помощника: файлы игры переносит cmd после выхода клиента. Текст
// сценария и списка проверяется целиком — ошибка в кавычках или в знаке
// процента в пути проявилась бы только на машине игрока.
public sealed class UpdateLaunchTests
{
    private string _game = null!;
    private ReleaseInstaller _installer = null!;

    [SetUp]
    public void SetUp()
    {
        _game = Path.Combine(Path.GetTempPath(), "kern_launch_" + Guid.NewGuid().ToString("N"));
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
    public void MoveList_QuotesBothEnds_OfEachLine()
    {
        var moves = new List<ReleaseMove>
        {
            new(@"C:\Game\Kern.exe", @"C:\Game\Kern.exe.old"),
            new(@"C:\Game\_update\9\files\Kern_Data\a.dll", @"C:\Game\Kern_Data\a.dll"),
        };

        string list = UpdateLaunch.BuildMoveList(moves);

        Assert.That(list, Is.EqualTo(
            "\"C:\\Game\\Kern.exe\" \"C:\\Game\\Kern.exe.old\"\r\n" +
            "\"C:\\Game\\_update\\9\\files\\Kern_Data\\a.dll\" \"C:\\Game\\Kern_Data\\a.dll\"\r\n"));
    }

    [Test]
    public void Script_WaitsForLock_ThenMovesByList_ThenStartsGame()
    {
        string script = UpdateLaunch.BuildScript(_installer, relaunch: true);
        string root = _installer.RootDirectory;

        Assert.That(script, Does.StartWith("@echo off\r\n"));
        Assert.That(script, Does.Contain(":wait\r\n"));
        Assert.That(script, Does.Contain($"move /Y \"{root}\\running.lock\" \"{root}\\running.chk\" >nul 2>&1\r\n"));
        Assert.That(script, Does.Contain("if not errorlevel 1 goto apply\r\n"));
        Assert.That(script, Does.Contain("if %TRIES% GEQ 60 exit /b 1\r\n"));
        Assert.That(script, Does.Contain(":apply\r\n"));
        Assert.That(script, Does.Contain(
            $"for /f \"usebackq eol=| delims=\" %%M in (\"{root}\\moves.txt\") do move /Y %%M >nul 2>&1\r\n"));
        Assert.That(script, Does.Contain("start \"\" /D \"" + _installer.GameDirectory + "\" "));
    }

    [Test]
    public void Script_WithoutRelaunch_DoesNotStartGame()
    {
        string script = UpdateLaunch.BuildScript(_installer, relaunch: false);

        Assert.That(script, Does.Not.Contain("start \"\""));
    }

    [Test]
    public void Script_DoublesPercentSignInPaths()
    {
        string game = Path.Combine(_game, "100% ready");
        Directory.CreateDirectory(game);
        var installer = new ReleaseInstaller(game, "Kern_Data");

        string script = UpdateLaunch.BuildScript(installer, relaunch: true);

        Assert.That(script, Does.Contain("100%% ready"));
        Assert.That(script, Does.Not.Contain("100% ready"));
    }

    [Test]
    public void DeleteArtifacts_RemovesHelperFiles()
    {
        Directory.CreateDirectory(_installer.RootDirectory);
        foreach (string name in new[] { UpdateLaunch.ScriptFileName, UpdateLaunch.MovesFileName, UpdateLaunch.LockFileName })
        {
            File.WriteAllText(Path.Combine(_installer.RootDirectory, name), string.Empty);
        }

        UpdateLaunch.DeleteArtifacts(_installer.RootDirectory);

        Assert.That(Directory.GetFiles(_installer.RootDirectory), Is.Empty);
    }
}
