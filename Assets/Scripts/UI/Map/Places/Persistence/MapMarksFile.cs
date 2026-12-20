#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Kern.UI.Map;

/// <summary>Слои карты мира, которые игрок включает и выключает в панели «Показывать».</summary>
[Flags]
public enum MapLayers
{
    None = 0,
    Marks = 1 << 0,
    Buildings = 1 << 1,
    TeleportLines = 1 << 2,
    GunRadii = 1 << 3,
    All = Marks | Buildings | TeleportLines | GunRadii,
}

/// <summary>Файл-спутник кэша карты мира: метки игрока и включённые слои. Один файл на мир.</summary>
[Serializable]
public sealed class MapPlacesSave
{
    public List<MapMark> Marks = new();
    public int Layers = (int)MapLayers.All;
}

// Файл-спутник кэша карты: «{мир}.map.marks.json» рядом с «{мир}.map». Тот же корень и то же
// имя мира — у каждого мира свои метки, вместе с кэшем они уходят. Сам кэш не трогается:
// его формат версионирован и мигрирует, ради меток менять версию незачем.
// Запись — как ProgrammatorProgramFile: временный файл с заменой, прерванная запись не
// оставляет человека без меток.
public sealed class MapMarksFile
{
    private const string Suffix = ".marks.json";

    public MapMarksFile(string mapFilePath)
    {
        if (string.IsNullOrWhiteSpace(mapFilePath))
        {
            throw new ArgumentException("Map file path is required.", nameof(mapFilePath));
        }

        MapFilePath = mapFilePath;
        SavePath = mapFilePath + Suffix;
    }

    /// <summary>Кэш мира, к которому относится файл-спутник.</summary>
    public string MapFilePath { get; }

    public string SavePath { get; }

    /// <summary>Относится ли файл к этому кэшу мира (иначе метки — другого мира).</summary>
    public bool BelongsTo(string mapFilePath) =>
        string.Equals(MapFilePath, mapFilePath, StringComparison.Ordinal);

    private string BackupPath => SavePath + ".backup";

    private string TemporaryPath => SavePath + ".tmp";

    public void Save(MapPlacesSave save)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
        string json = JsonUtility.ToJson(save, prettyPrint: true);
        byte[] payload = Encoding.UTF8.GetBytes(json);

        try
        {
            using (var stream = new FileStream(
                       TemporaryPath,
                       FileMode.Create,
                       FileAccess.Write,
                       FileShare.None))
            {
                stream.Write(payload, 0, payload.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(SavePath))
            {
                File.Replace(TemporaryPath, SavePath, BackupPath);
            }
            else
            {
                File.Move(TemporaryPath, SavePath);
            }
        }
        finally
        {
            if (File.Exists(TemporaryPath))
            {
                File.Delete(TemporaryPath);
            }
        }
    }

    // Битый или неполный файл не лишает меток: читается запасной, иначе — пустой набор.
    public MapPlacesSave Load()
    {
        MapPlacesSave? save = TryRead(SavePath) ?? TryRead(BackupPath);
        if (save == null)
        {
            return new MapPlacesSave();
        }

        save.Layers = (int)(MapLayers)Math.Clamp(save.Layers, 0, (int)MapLayers.All);
        return save;
    }

    private MapPlacesSave? TryRead(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(path);
            // JsonUtility прощает мусор: «broken» читается как пустой объект. Файл без
            // поля Marks — не наши данные, читается запасной.
            if (!json.Contains("\"Marks\"", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Map places file '{path}' has no Marks field.");
            }

            MapPlacesSave? save = JsonUtility.FromJson<MapPlacesSave>(json);
            if (save == null)
            {
                throw new InvalidDataException($"Map places file '{path}' is empty or invalid.");
            }

            save.Marks ??= new List<MapMark>();
            return save;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[MapMarks] Could not read '{path}': {ex.Message}");
            return null;
        }
    }
}
