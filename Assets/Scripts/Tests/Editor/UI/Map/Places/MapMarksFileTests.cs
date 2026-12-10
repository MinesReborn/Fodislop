#nullable enable

using System.Collections.Generic;
using System.IO;
using Kern.UI.Map;
using NUnit.Framework;

namespace Kern.Tests.UI;

[TestFixture]
public sealed class MapMarksFileTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kern-map-marks-tests", System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string MapPath => Path.Combine(_directory, "pallada.map");

    [Test]
    public void Save_Then_Load_RoundTripsMarksAndLayers()
    {
        var file = new MapMarksFile(MapPath);
        var save = new MapPlacesSave
        {
            Marks = { new MapMark(1, 120, 340, "База", 3), new MapMark(2, 10, 20, "Шахта", 7) },
            Layers = (int)(MapLayers.Marks | MapLayers.GunRadii),
        };

        file.Save(save);
        MapPlacesSave loaded = file.Load();

        Assert.That(file.SavePath, Is.EqualTo(MapPath + ".marks.json"), "Файл-спутник лежит рядом с кэшем карты.");
        Assert.That(loaded.Marks, Has.Count.EqualTo(2));
        Assert.That(loaded.Marks[0], Is.EqualTo(new MapMark(1, 120, 340, "База", 3)));
        Assert.That(loaded.Marks[1].Name, Is.EqualTo("Шахта"));
        Assert.That(loaded.Layers, Is.EqualTo(save.Layers));
    }

    [Test]
    public void Save_IsAtomic_NoTemporaryFileLeftBehind()
    {
        var file = new MapMarksFile(MapPath);

        file.Save(new MapPlacesSave { Marks = { new MapMark(1, 1, 2, "A", 0) } });
        file.Save(new MapPlacesSave { Marks = { new MapMark(1, 1, 2, "B", 0) } });

        Assert.That(File.Exists(file.SavePath), Is.True);
        Assert.That(File.Exists(file.SavePath + ".tmp"), Is.False, "Временный файл убирается после записи.");
        Assert.That(File.Exists(file.SavePath + ".backup"), Is.True, "Прошлое содержимое остаётся запасным.");
        Assert.That(file.Load().Marks[0].Name, Is.EqualTo("B"));
    }

    [Test]
    public void Load_MissingFile_ReturnsEmptySaveWithAllLayers()
    {
        MapPlacesSave loaded = new MapMarksFile(MapPath).Load();

        Assert.That(loaded.Marks, Is.Empty);
        Assert.That(loaded.Layers, Is.EqualTo((int)MapLayers.All), "Слои по умолчанию включены.");
    }

    [Test]
    public void Load_CorruptFile_FallsBackToEmptySave()
    {
        var file = new MapMarksFile(MapPath);
        Directory.CreateDirectory(_directory);
        File.WriteAllText(file.SavePath, "{ this is not json");

        MapPlacesSave loaded = file.Load();

        Assert.That(loaded, Is.Not.Null, "Битый файл не бросает — читается пустой набор.");
        Assert.That(loaded.Marks, Is.Empty);
        Assert.That(loaded.Layers, Is.EqualTo((int)MapLayers.All));
    }

    [Test]
    public void Load_CorruptMainFile_FallsBackToBackup()
    {
        var file = new MapMarksFile(MapPath);
        file.Save(new MapPlacesSave { Marks = { new MapMark(1, 5, 6, "Запасной", 2) } });
        File.WriteAllText(file.SavePath, "broken");

        MapPlacesSave loaded = file.Load();

        Assert.That(loaded.Marks, Has.Count.EqualTo(1), "Основной файл бит — читается запасной.");
        Assert.That(loaded.Marks[0].Name, Is.EqualTo("Запасной"));
    }

    [Test]
    public void Load_ClampsUnknownLayerBits_ToAllLayers()
    {
        var file = new MapMarksFile(MapPath);
        file.Save(new MapPlacesSave { Layers = 999 });

        Assert.That(file.Load().Layers, Is.EqualTo((int)MapLayers.All));
    }

    [Test]
    public void Constructor_RejectsEmptyPath()
    {
        Assert.That(
            () => _ = new MapMarksFile("  "),
            Throws.TypeOf<System.ArgumentException>());
    }
}
