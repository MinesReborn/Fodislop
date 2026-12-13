#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;

namespace Kern.Editor;

/// <summary>
/// Генерирует метаданные FMOD-проекта (KernAudio) для клиентских UI-звуков:
/// папку событий "ui" и события event:/ui/hover|click|toggle из wav-файлов в
/// KernAudio/Assets/UI. FMOD 2.x хранит проект в Metadata/*.xml, поэтому
/// события создаются без ручной работы в FMOD Studio — по образцу существующих
/// событий sfx/*: полный граф объектов Event + AudioFile, маршрутизация
/// EventMixerMaster → MixerGroup "ui" (шина bus:/ui). Идемпотентно: уже
/// существующие события/файлы не дублируются. После генерации запускает
/// сборку банков (FmodBankBuilder).
/// </summary>
public static class FmodUiEventGenerator
{
    private const string FmodProjectPath = "KernAudio";
    private const string MetadataPath = FmodProjectPath + "/Metadata";
    private const string SourceFolder = "UI";
    private const string UiEventFolderName = "ui";
    private const string UiMixerGroupName = "ui";
    private const string SerializationModel = "Studio.02.03.00";

    private static readonly UiSoundDefinition[] s_definitions =
    {
        new("hover", "ui_hover.wav"),
        new("click", "ui_click.wav"),
        new("toggle_on", "ui_toggle_on.wav"),
        new("toggle_off", "ui_toggle_off.wav"),
        new("dropdown", "ui_dropdown.wav"),
        new("type", "ui_type.wav"),
        new("celebrate", "ui_celebrate.wav"),
    };

    [MenuItem("Kern/Audio/Generate UI Sound Events")]
    public static void Generate()
    {
        try
        {
            GenerateCore();
        }
        catch (Exception exception)
        {
            Debug.LogError($"[FmodUiEventGenerator] {exception.Message}");
        }
    }

    private static void GenerateCore()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string metadataRoot = Path.Combine(projectRoot, MetadataPath);
        foreach (string requiredFolder in new[] { "Event", "EventFolder", "AudioFile", "Asset", "Bank", "Group" })
        {
            if (!Directory.Exists(Path.Combine(metadataRoot, requiredFolder)))
            {
                throw new InvalidOperationException(
                    $"FMOD metadata folder is missing: {requiredFolder}. Is '{FmodProjectPath}' a Studio {SerializationModel} project?");
            }
        }

        Guid masterEventFolderId = FindGuidByClass(metadataRoot, "EventFolder", "MasterEventFolder");
        Guid masterAssetFolderId = FindGuidByClass(metadataRoot, "Asset", "MasterAssetFolder");
        Guid masterBankId = FindMasterBankId(metadataRoot);
        Guid mixerMasterId = FindMixerMasterId(metadataRoot);
        Guid uiMixerGroupId = FindMixerGroupIdByName(metadataRoot, UiMixerGroupName);

        Guid uiEventFolderId = FindOrCreateUiEventFolder(metadataRoot, masterEventFolderId);

        int created = 0;
        foreach (UiSoundDefinition definition in s_definitions)
        {
            if (FindEventIdByName(metadataRoot, definition.EventName) != null)
            {
                Debug.Log($"[FmodUiEventGenerator] Event 'ui/{definition.EventName}' already exists — skipped.");
                continue;
            }

            string sourcePath = Path.Combine(projectRoot, FmodProjectPath, "Assets", SourceFolder, definition.SourceFileName);
            if (!File.Exists(sourcePath))
            {
                throw new InvalidOperationException(
                    $"Source sound '{definition.SourceFileName}' is missing at '{sourcePath}'. " +
                    "Put hover/click/toggle wav files into KernAudio/Assets/UI and re-run.");
            }

            WavInfo info = ReadWavInfo(sourcePath);
            string assetPath = $"{SourceFolder}/{definition.SourceFileName}";
            Guid audioFileId = FindOrCreateAudioFile(metadataRoot, masterAssetFolderId, assetPath, info);
            CreateEvent(metadataRoot, uiEventFolderId, masterBankId, mixerMasterId, uiMixerGroupId, audioFileId, info, definition.EventName);
            created++;
            Debug.Log($"[FmodUiEventGenerator] Created event 'ui/{definition.EventName}' from '{definition.SourceFileName}' " +
                $"({info.SampleRateHz} Hz, {info.Channels} ch, {info.LengthSeconds:0.###} s).");
        }

        Debug.Log($"[FmodUiEventGenerator] Done: {created} event(s) created. Building banks...");
        FmodBankBuilder.SyncBanks();
    }

    // --- Поиск существующих объектов проекта ---

    private static Guid FindGuidByClass(string metadataRoot, string folder, string className)
    {
        string directory = Path.Combine(metadataRoot, folder);
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XDocument document = XDocument.Load(file);
            XElement? rootObject = document.Root?.Elements("object").FirstOrDefault();
            if (rootObject?.Attribute("class")?.Value == className && TryGetId(rootObject, out Guid id))
            {
                return id;
            }
        }

        throw new InvalidOperationException($"No '{className}' object found in Metadata/{folder}.");
    }

    private static Guid FindMasterBankId(string metadataRoot)
    {
        string directory = Path.Combine(metadataRoot, "Bank");
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XElement? bank = XDocument.Load(file).Root?.Elements("object")
                .FirstOrDefault(element => element.Attribute("class")?.Value == "Bank");
            XElement? isMaster = bank?.Elements("property")
                .FirstOrDefault(property => property.Attribute("name")?.Value == "isMasterBank")
                ?.Element("value");
            if (isMaster?.Value == "true" && TryGetId(bank!, out Guid id))
            {
                return id;
            }
        }

        throw new InvalidOperationException("No master bank found in Metadata/Bank.");
    }

    private static Guid FindMixerMasterId(string metadataRoot)
    {
        XElement? mixerMaster = XDocument.Load(Path.Combine(metadataRoot, "Master.xml")).Root
            ?.Elements("object").FirstOrDefault(element => element.Attribute("class")?.Value == "MixerMaster");
        if (mixerMaster != null && TryGetId(mixerMaster, out Guid id))
        {
            return id;
        }

        throw new InvalidOperationException("No MixerMaster found in Metadata/Master.xml.");
    }

    private static Guid FindMixerGroupIdByName(string metadataRoot, string groupName)
    {
        string directory = Path.Combine(metadataRoot, "Group");
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XElement? group = XDocument.Load(file).Root?.Elements("object")
                .FirstOrDefault(element => element.Attribute("class")?.Value == "MixerGroup");
            string? name = group?.Elements("property")
                .FirstOrDefault(property => property.Attribute("name")?.Value == "name")
                ?.Element("value")?.Value;
            if (name == groupName && group != null && TryGetId(group, out Guid id))
            {
                return id;
            }
        }

        throw new InvalidOperationException(
            $"Mixer group '{groupName}' (bus:/{groupName}) is missing from the FMOD project — add it in FMOD Studio.");
    }

    private static Guid? FindEventIdByName(string metadataRoot, string eventName)
    {
        string directory = Path.Combine(metadataRoot, "Event");
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XElement? @event = XDocument.Load(file).Root?.Elements("object")
                .FirstOrDefault(element => element.Attribute("class")?.Value == "Event");
            string? name = @event?.Elements("property")
                .FirstOrDefault(property => property.Attribute("name")?.Value == "name")
                ?.Element("value")?.Value;
            if (name == eventName && @event != null && TryGetId(@event, out Guid id))
            {
                return id;
            }
        }

        return null;
    }

    private static Guid FindOrCreateUiEventFolder(string metadataRoot, Guid masterEventFolderId)
    {
        string directory = Path.Combine(metadataRoot, "EventFolder");
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XElement? folder = XDocument.Load(file).Root?.Elements("object")
                .FirstOrDefault(element => element.Attribute("class")?.Value == "EventFolder");
            string? name = folder?.Elements("property")
                .FirstOrDefault(property => property.Attribute("name")?.Value == "name")
                ?.Element("value")?.Value;
            if (name == UiEventFolderName && folder != null && TryGetId(folder, out Guid id))
            {
                return id;
            }
        }

        Guid newId = Guid.NewGuid();
        XElement destination = new XElement("destination", masterEventFolderId.AsFmodGuid());
        XElement root = new XElement("objects", new XAttribute("serializationModel", SerializationModel),
            new XElement("object", new XAttribute("class", "EventFolder"), new XAttribute("id", newId.AsFmodGuid()),
                new XElement("property", new XAttribute("name", "name"),
                    new XElement("value", UiEventFolderName)),
                new XElement("relationship", new XAttribute("name", "folder"), destination)));
        WriteMetadata(Path.Combine(directory, $"{newId.AsFmodGuid()}.xml"), root);
        return newId;
    }

    private static Guid FindOrCreateAudioFile(string metadataRoot, Guid masterAssetFolderId, string assetPath, WavInfo info)
    {
        string directory = Path.Combine(metadataRoot, "AudioFile");
        foreach (string file in Directory.GetFiles(directory, "*.xml"))
        {
            XElement? audioFile = XDocument.Load(file).Root?.Elements("object")
                .FirstOrDefault(element => element.Attribute("class")?.Value == "AudioFile");
            string? path = audioFile?.Elements("property")
                .FirstOrDefault(property => property.Attribute("name")?.Value == "assetPath")
                ?.Element("value")?.Value;
            if (path == assetPath && audioFile != null && TryGetId(audioFile, out Guid id))
            {
                return id;
            }
        }

        Guid newId = Guid.NewGuid();
        XElement root = new XElement("objects", new XAttribute("serializationModel", SerializationModel),
            new XElement("object", new XAttribute("class", "AudioFile"), new XAttribute("id", newId.AsFmodGuid()),
                new XElement("property", new XAttribute("name", "assetPath"),
                    new XElement("value", assetPath)),
                new XElement("property", new XAttribute("name", "frequencyInKHz"),
                    new XElement("value", ((float)(info.SampleRateHz / 1000.0)).ToString("R", CultureInfo.InvariantCulture))),
                new XElement("property", new XAttribute("name", "channelCount"),
                    new XElement("value", info.Channels.ToString(CultureInfo.InvariantCulture))),
                new XElement("property", new XAttribute("name", "length"),
                    new XElement("value", info.LengthSeconds.ToString("R", CultureInfo.InvariantCulture))),
                new XElement("relationship", new XAttribute("name", "masterAssetFolder"),
                    new XElement("destination", masterAssetFolderId.AsFmodGuid()))));
        WriteMetadata(Path.Combine(directory, $"{newId.AsFmodGuid()}.xml"), root);
        return newId;
    }

    // --- Создание события (граф объектов как у событий sfx/*) ---

    private static void CreateEvent(
        string metadataRoot,
        Guid uiEventFolderId,
        Guid masterBankId,
        Guid mixerMasterId,
        Guid uiMixerGroupId,
        Guid audioFileId,
        WavInfo info,
        string eventName)
    {
        Guid eventId = Guid.NewGuid();
        Guid eventMixerId = Guid.NewGuid();
        Guid masterTrackId = Guid.NewGuid();
        Guid mixerInputId = Guid.NewGuid();
        Guid automatablePropertiesId = Guid.NewGuid();
        Guid markerTrackId = Guid.NewGuid();
        Guid groupTrackId = Guid.NewGuid();
        Guid timelineId = Guid.NewGuid();
        Guid eventMixerMasterId = Guid.NewGuid();
        Guid inputEffectChainId = Guid.NewGuid();
        Guid inputPannerId = Guid.NewGuid();
        Guid inputFaderId = Guid.NewGuid();
        Guid masterEffectChainId = Guid.NewGuid();
        Guid masterPannerId = Guid.NewGuid();
        Guid masterFaderId = Guid.NewGuid();
        Guid singleSoundId = Guid.NewGuid();
        Guid mixerGroupId = Guid.NewGuid();
        Guid groupEffectChainId = Guid.NewGuid();
        Guid groupPannerId = Guid.NewGuid();
        Guid groupFaderId = Guid.NewGuid();

        static XElement Destination(Guid id) => new XElement("destination", id.AsFmodGuid());
        static XElement Relationship(string name, Guid destination) =>
            new XElement("relationship", new XAttribute("name", name), Destination(destination));
        static XElement Property(string name, string value) =>
            new XElement("property", new XAttribute("name", name), new XElement("value", value));
        static XElement Object(string className, Guid id, params object[] content) =>
            new XElement("object", new XAttribute("class", className), new XAttribute("id", id.AsFmodGuid()), content);

        XElement root = new XElement("objects", new XAttribute("serializationModel", SerializationModel),
            Object("Event", eventId,
                Property("name", eventName),
                Property("outputFormat", "1"),
                Relationship("folder", uiEventFolderId),
                Relationship("mixer", eventMixerId),
                Relationship("masterTrack", masterTrackId),
                Relationship("mixerInput", mixerInputId),
                Relationship("automatableProperties", automatablePropertiesId),
                Relationship("markerTracks", markerTrackId),
                Relationship("groupTracks", groupTrackId),
                Relationship("timeline", timelineId),
                Relationship("banks", masterBankId)),
            Object("EventMixer", eventMixerId,
                Relationship("masterBus", eventMixerMasterId)),
            Object("MasterTrack", masterTrackId,
                Relationship("mixerGroup", eventMixerMasterId)),
            Object("MixerInput", mixerInputId,
                Relationship("effectChain", inputEffectChainId),
                Relationship("panner", inputPannerId),
                Relationship("output", mixerMasterId)),
            Object("EventAutomatableProperties", automatablePropertiesId),
            Object("MarkerTrack", markerTrackId),
            Object("GroupTrack", groupTrackId,
                Relationship("modules", singleSoundId),
                Relationship("mixerGroup", mixerGroupId)),
            Object("Timeline", timelineId,
                Relationship("modules", singleSoundId)),
            // Маршрутизация события в шину bus:/ui происходит здесь: выход
            // мастер-дорожки события — MixerGroup "ui" проекта.
            Object("EventMixerMaster", eventMixerMasterId,
                Relationship("effectChain", masterEffectChainId),
                Relationship("panner", masterPannerId),
                Relationship("output", uiMixerGroupId),
                Relationship("mixer", eventMixerId)),
            Object("MixerBusEffectChain", inputEffectChainId,
                Relationship("effects", inputFaderId)),
            Object("MixerBusPanner", inputPannerId),
            Object("SingleSound", singleSoundId,
                Property("length", info.LengthSeconds.ToString("R", CultureInfo.InvariantCulture)),
                Relationship("audioFile", audioFileId)),
            Object("EventMixerGroup", mixerGroupId,
                Property("name", "AudioTrack"),
                Relationship("effectChain", groupEffectChainId),
                Relationship("panner", groupPannerId),
                Relationship("output", eventMixerMasterId)),
            Object("MixerBusEffectChain", masterEffectChainId,
                Relationship("effects", masterFaderId)),
            Object("MixerBusPanner", masterPannerId),
            Object("MixerBusEffectChain", groupEffectChainId,
                Relationship("effects", groupFaderId)),
            Object("MixerBusPanner", groupPannerId),
            Object("MixerBusFader", inputFaderId),
            Object("MixerBusFader", masterFaderId),
            Object("MixerBusFader", groupFaderId));

        WriteMetadata(Path.Combine(metadataRoot, "Event", $"{eventId.AsFmodGuid()}.xml"), root);
    }

    // --- Утилиты ---

    private static void WriteMetadata(string path, XElement root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        XmlWriterSettings settings = new()
        {
            Encoding = new System.Text.UTF8Encoding(false),
            Indent = true,
            IndentChars = "\t",
            OmitXmlDeclaration = false,
        };
        using XmlWriter writer = XmlWriter.Create(path, settings);
        root.Save(writer);
    }

    private static bool TryGetId(XElement element, out Guid id)
    {
        return Guid.TryParseExact(element.Attribute("id")?.Value.Trim('{', '}'), "D", out id);
    }

    private static string AsFmodGuid(this Guid id) => "{" + id.ToString("D").ToLowerInvariant() + "}";

    // --- Разбор WAV: частота, каналы, длина (fmt + data-чанки RIFF) ---

    private readonly record struct WavInfo(int SampleRateHz, int Channels, double LengthSeconds);

    private static WavInfo ReadWavInfo(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (reader.BaseStream.Length < 12)
        {
            throw new InvalidOperationException($"'{path}' is not a RIFF file (too short).");
        }

        string riffTag = new string(reader.ReadChars(4));
        reader.BaseStream.Seek(4, SeekOrigin.Current); // размер RIFF-контейнера
        string waveTag = new string(reader.ReadChars(4));
        if (riffTag != "RIFF" || waveTag != "WAVE")
        {
            throw new InvalidOperationException($"'{path}' is not a WAV file. Конвертируйте звук в WAV и повторите.");
        }

        int channels = 0;
        int sampleRateHz = 0;
        int bitsPerSample = 0;
        long dataBytes = -1;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string chunkId = new string(reader.ReadChars(4));
            uint chunkSize = reader.ReadUInt32();
            long nextChunk = reader.BaseStream.Position + chunkSize + (chunkSize & 1); // RIFF-чанки выровнены по слову
            switch (chunkId)
            {
                case "fmt ":
                    reader.ReadUInt16(); // формат (PCM/float/extensible)
                    channels = reader.ReadUInt16();
                    sampleRateHz = reader.ReadInt32();
                    reader.ReadInt32(); // байтрейт
                    reader.ReadUInt16(); // блок
                    bitsPerSample = reader.ReadUInt16();
                    break;
                case "data":
                    dataBytes = chunkSize;
                    break;
            }

            reader.BaseStream.Seek(nextChunk, SeekOrigin.Begin);
            if (dataBytes >= 0 && bitsPerSample > 0)
            {
                break;
            }
        }

        if (bitsPerSample <= 0 || channels <= 0 || sampleRateHz <= 0 || dataBytes <= 0)
        {
            throw new InvalidOperationException(
                $"'{path}': не удалось прочитать fmt/data чанки WAV. Используйте обычный PCM/float WAV.");
        }

        double frameBytes = channels * (bitsPerSample / 8.0);
        return new WavInfo(sampleRateHz, channels, dataBytes / (sampleRateHz * frameBytes));
    }

    private sealed record UiSoundDefinition(string EventName, string SourceFileName);
}
