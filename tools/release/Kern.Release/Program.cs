using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Kern.Update;
using MinesServer.Data;
using Newtonsoft.Json;

namespace Kern.Release;

/// <summary>Ошибка, которую показываем пользователю как есть.</summary>
internal sealed class ReleaseException(string message) : Exception(message);

/// <summary>
/// Подписанный релиз клиента: keygen (пара ключей), pack (сборка → архив с
/// манифестом и подписью), layout (сборка → самообновляемая установка),
/// verify (проверка архива открытым ключом).
/// Архив — это каталог версии в том виде, в каком его читает клиент:
/// manifest.json, manifest.sig и files/…
/// </summary>
internal static class Program
{
    private const string VersionSourceRelativePath = "Assets/Scripts/Networking/Processing/Contracts/Version/ClientProtocolVersion.cs";
    private const string PrivateKeyFileName = "kern-release-private.json";
    private const string PublicKeyName = "kern-release-public.json";
    private const string FilesPrefix = ClientReleaseManifest.FilesDirectoryName + "/";
    private const string LauncherConfigExtension = ".config";

    // Данные игрока и следы обновления живут рядом с исполняемым файлом
    // (PlayerDataRoot); в релиз они не попадают. Чистая сборка их не содержит —
    // список страхует упаковку из рабочей папки.
    private static readonly string[] s_excludedDirectories =
    [
        "Kern_BackUpThisFolder_ButDontShipItWithYourGame",
        "_update",
        "Config",
        "Settings",
        "Diagnostics",
        "DummyServer",
        "DummyServerMaps",
        "Assets",
        "Textures",
        "AssetCache",
        "D3D12",
    ];

    // Имена — как в клиенте: PlayerDataRoot, AuthTokenManager, MarkerSearch,
    // ProgrammatorProgramFile, MapStorage.
    private static readonly string[] s_excludedFiles =
    [
        "data.install",
        "programmator.json",
        "auth_token.txt",
        "tool_marker_pins.txt",
    ];

    private static readonly string[] s_excludedExtensions =
    [
        ".map",
        ".log",
        ".old",
        ".tmp",
        ".pdb",
    ];

    private static int Main(string[] args)
    {
        try
        {
            return args.FirstOrDefault() switch
            {
                "keygen" => Keygen(Parse(args[1..])),
                "pack" => Pack(Parse(args[1..])),
                "layout" => Layout(Parse(args[1..])),
                "verify" => Verify(Parse(args[1..])),
                _ => Usage(),
            };
        }
        catch (Exception exception) when (exception is ReleaseException or IOException or UnauthorizedAccessException
                                           or ClientReleaseFormatException or CryptographicException or InvalidDataException
                                           or JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"ОШИБКА: {exception.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            """
            kern-release - подписанный релиз клиента

              keygen  [--out <каталог>]
                      пара ключей RSA: kern-release-private.json (секрет, хранится только
                      в секретах CI) и kern-release-public.json (в config.json сервера
                      и в код клиента).

              pack    --build <каталог сборки> --key <закрытый ключ>
                      [--platform win-x64] [--version N] [--expected-version N]
                      [--build-name 9.0.0] [--notes "текст" | --notes-file <файл>]
                      [--out <файл.zip | каталог>] [--client-version <ClientProtocolVersion.cs>]
                      Архив kern-client-<версия>-<платформа>.zip. Версия по умолчанию -
                      константа ClientVersion клиента; --expected-version сверяется с ней
                      (номер тега в CI), несовпадение падает.

              layout  --build <каталог сборки> --root <каталог установки>
                      [--platform win-x64] [--version N] [--expected-version N]
                      [--out <файл.zip | каталог>] [--client-version <ClientProtocolVersion.cs>]
                      Самообновляемая установка: versions/<версия>/ с файлами сборки,
                      Kern.Launcher.exe в корне (из сборки) и «current» = <версия>.
                      --out — ещё и архив установки kern-install-<версия>-<платформа>.zip.
                      Каталог версии уже существует - ошибка: версии не меняются на месте.

              verify  --archive <файл.zip> --key <открытый ключ>
            """);
        return 2;
    }

    private static int Keygen(Dictionary<string, string> options)
    {
        string directory = options.GetValueOrDefault("out") ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(directory);
        string privatePath = Path.Combine(directory, PrivateKeyFileName);
        if (File.Exists(privatePath))
        {
            throw new ReleaseException($"{privatePath} уже существует - существующий ключ не перезаписывают.");
        }

        using RSA rsa = RSA.Create(3072);
        RSAParameters keyPair = rsa.ExportParameters(true);
        File.WriteAllText(privatePath, JsonConvert.SerializeObject(keyPair, Formatting.Indented));
        string publicJson = ClientReleaseManifestCodec.ExportPublicKey(keyPair);
        File.WriteAllText(Path.Combine(directory, PublicKeyName), publicJson);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Console.WriteLine($"Закрытый ключ: {privatePath}");
        Console.WriteLine($"Открытый ключ: {Path.Combine(directory, PublicKeyName)}");
        Console.WriteLine();
        Console.WriteLine("В config.json сервера (ClientReleasePublicKey):");
        Console.WriteLine(publicJson);
        Console.WriteLine();
        Console.WriteLine("В код клиента (ReleaseSigningKey.PublicKeyJson):");
        Console.WriteLine("    public const string PublicKeyJson = \"\"\"");
        foreach (string line in publicJson.Split('\n'))
        {
            Console.WriteLine("        " + line.TrimEnd('\r'));
        }

        Console.WriteLine("        \"\"\";");
        return 0;
    }

    private static int Pack(Dictionary<string, string> options)
    {
        string build = Require(options, "build");
        string keyPath = Require(options, "key");
        string platform = options.GetValueOrDefault("platform") ?? ClientReleasePlatform.WindowsX64;
        if (!ClientReleasePlatform.IsPlatformId(platform))
        {
            throw new ReleaseException($"Неизвестный идентификатор платформы: {platform}");
        }

        if (!Directory.Exists(build))
        {
            throw new ReleaseException($"Каталога сборки нет: {build}");
        }

        int version = options.TryGetValue("version", out string? explicitVersion)
            ? ParseVersion(explicitVersion, "--version")
            : ReadClientVersion(options.GetValueOrDefault("client-version"));
        if (options.TryGetValue("expected-version", out string? expected) && ParseVersion(expected, "--expected-version") != version)
        {
            throw new ReleaseException(
                $"Версия тега {expected} не совпадает с версией клиента {version} ({VersionSourceRelativePath}).");
        }

        string notes = options.TryGetValue("notes-file", out string? notesFile)
            ? File.ReadAllText(notesFile)
            : options.GetValueOrDefault("notes") ?? string.Empty;

        List<ClientReleaseFile> files = EnumerateBuildFiles(build)
            .Select(path => new ClientReleaseFile
            {
                Path = path,
                Size = new FileInfo(Path.Combine(build, path)).Length,
                Sha256 = ClientReleaseManifestCodec.ComputeSha256Hex(Path.Combine(build, path)),
            })
            .ToList();
        var manifest = new ClientReleaseManifest
        {
            Version = version,
            Platform = platform,
            Build = options.GetValueOrDefault("build-name") ?? $"{version}.0.0",
            Notes = notes.Trim(),
            Files = files,
            TotalSize = files.Sum(file => file.Size),
        };

        using RSA key = RSA.Create();
        key.ImportParameters(ReadKey(keyPath, privateRequired: true));
        byte[] document = ClientReleaseManifestCodec.Serialize(manifest);
        byte[] signature = ClientReleaseManifestCodec.Sign(document, key);

        string output = ResolveOutput(options.GetValueOrDefault("out"), version, platform);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using (ZipArchive zip = ZipFile.Open(output, ZipArchiveMode.Create))
        {
            WriteEntry(zip, ClientReleaseManifest.ManifestFileName, document);
            WriteEntry(zip, ClientReleaseManifest.SignatureFileName, signature);
            foreach (ClientReleaseFile file in files)
            {
                ZipFileExtensions.CreateEntryFromFile(zip, Path.Combine(build, file.Path), FilesPrefix + file.Path, CompressionLevel.Optimal);
            }
        }

        // Архив проверяется тем же путём, что и на сервере при импорте.
        VerifyArchive(output, key.ExportParameters(false));

        Console.WriteLine($"Релиз {version} ({platform}) собран: {files.Count} файлов, {manifest.TotalSize} байт");
        Console.WriteLine($"Файл: {Path.GetFullPath(output)} ({new FileInfo(output).Length} байт)");
        Console.WriteLine($"SHA-256 архива: {ClientReleaseManifestCodec.ComputeSha256Hex(output)}");
        return 0;
    }

    /// <summary>
    /// Самообновляемая установка из свежей сборки. Клиент затем дополняет её
    /// сам: versions/<номер>.downloading → versions/<номер>, переключение —
    /// запись «current».
    /// </summary>
    private static int Layout(Dictionary<string, string> options)
    {
        string build = Require(options, "build");
        string root = Path.GetFullPath(Require(options, "root"));
        string platform = options.GetValueOrDefault("platform") ?? ClientReleasePlatform.WindowsX64;
        if (!ClientReleasePlatform.IsPlatformId(platform))
        {
            throw new ReleaseException($"Неизвестный идентификатор платформы: {platform}");
        }

        if (!Directory.Exists(build))
        {
            throw new ReleaseException($"Каталога сборки нет: {build}");
        }

        int version = options.TryGetValue("version", out string? explicitVersion)
            ? ParseVersion(explicitVersion, "--version")
            : ReadClientVersion(options.GetValueOrDefault("client-version"));
        if (options.TryGetValue("expected-version", out string? expected) && ParseVersion(expected, "--expected-version") != version)
        {
            throw new ReleaseException(
                $"Версия тега {expected} не совпадает с версией клиента {version} ({VersionSourceRelativePath}).");
        }

        string launcher = Path.Combine(build, UpdateLayout.LauncherFileName);
        if (!File.Exists(launcher))
        {
            throw new ReleaseException(
                $"В сборке нет {UpdateLayout.LauncherFileName}: соберите его (tools/launcher/Kern.Launcher) и положите в {build}.");
        }

        string versionNumber = version.ToString(CultureInfo.InvariantCulture);
        string versionDirectory = Path.Combine(root, UpdateLayout.VersionsDirectoryName, versionNumber);
        if (Directory.Exists(versionDirectory))
        {
            throw new ReleaseException(
                $"{versionDirectory} уже существует. Версии не меняются на месте: соберите другую версию или уберите каталог.");
        }

        Directory.CreateDirectory(versionDirectory);
        int count;
        try
        {
            count = CopyBuild(build, versionDirectory);
            File.Copy(launcher, Path.Combine(root, UpdateLayout.LauncherFileName), overwrite: true);
            string launcherConfig = launcher + LauncherConfigExtension;
            if (File.Exists(launcherConfig))
            {
                File.Copy(launcherConfig, Path.Combine(root, UpdateLayout.LauncherFileName + LauncherConfigExtension), overwrite: true);
            }

            File.WriteAllText(Path.Combine(root, UpdateLayout.CurrentFileName), versionNumber + Environment.NewLine);
        }
        catch
        {
            try
            {
                Directory.Delete(versionDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Недоделанная версия останется: следующая попытка укажет на каталог.
            }

            throw;
        }

        Console.WriteLine($"Установка собрана: версия {version} в {versionDirectory} ({count} файлов)");
        Console.WriteLine($"Запуск: {Path.Combine(root, UpdateLayout.LauncherFileName)}");

        string? output = options.GetValueOrDefault("out");
        if (string.IsNullOrWhiteSpace(output))
        {
            return 0;
        }

        string archivePath = output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            ? output
            : Path.Combine(output, $"kern-install-{versionNumber}-{platform}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(archivePath))!);
        File.Delete(archivePath);
        var enumeration = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false };
        using (ZipArchive zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            foreach (string path in Directory.EnumerateFiles(root, "*", enumeration))
            {
                ZipFileExtensions.CreateEntryFromFile(
                    zip,
                    path,
                    Path.GetRelativePath(root, path).Replace('\\', '/'),
                    CompressionLevel.Fastest);
            }
        }

        Console.WriteLine($"Архив установки: {Path.GetFullPath(archivePath)} ({new FileInfo(archivePath).Length} байт)");
        return 0;
    }

    private static int CopyBuild(string build, string destination)
    {
        int count = 0;
        foreach (string relative in EnumerateBuildFiles(build))
        {
            string target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(build, relative), target);
            count++;
        }

        return count;
    }

    private static int Verify(Dictionary<string, string> options)
    {
        ClientReleaseManifest manifest = VerifyArchive(
            Require(options, "archive"),
            ReadKey(Require(options, "key"), privateRequired: false));

        Console.WriteLine($"Архив верен: релиз {manifest.Version} ({manifest.Platform}), {manifest.Files.Count} файлов, {manifest.TotalSize} байт");
        return 0;
    }

    /// <summary>
    /// Подпись, состав и хеши: всё то, что перепроверит сервер при импорте.
    /// </summary>
    private static ClientReleaseManifest VerifyArchive(string archivePath, RSAParameters publicKey)
    {
        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        ZipArchiveEntry manifestEntry = archive.GetEntry(ClientReleaseManifest.ManifestFileName)
            ?? throw new ReleaseException("В архиве нет manifest.json");
        ZipArchiveEntry signatureEntry = archive.GetEntry(ClientReleaseManifest.SignatureFileName)
            ?? throw new ReleaseException("В архиве нет manifest.sig");
        ClientReleaseManifest manifest = ClientReleaseManifestCodec.ParseVerified(
            ReadEntry(manifestEntry),
            ReadEntry(signatureEntry),
            publicKey);

        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName;
            if (name.StartsWith(FilesPrefix, StringComparison.Ordinal) && !name.EndsWith('/'))
            {
                present.Add(name[FilesPrefix.Length..]);
            }
        }

        foreach (ClientReleaseFile file in manifest.Files)
        {
            if (!present.Remove(file.Path))
            {
                throw new ReleaseException($"В архиве нет файла из манифеста: {file.Path}");
            }

            ZipArchiveEntry entry = archive.GetEntry(FilesPrefix + file.Path)!;
            using Stream stream = entry.Open();
            if (entry.Length != file.Size || !string.Equals(HashStream(stream), file.Sha256, StringComparison.Ordinal))
            {
                throw new ReleaseException($"Файл не совпал с манифестом: {file.Path}");
            }
        }

        if (present.Count > 0)
        {
            throw new ReleaseException($"В архиве лишние файлы: {string.Join(", ", present)}");
        }

        return manifest;
    }

    private static string HashStream(Stream stream)
    {
        using SHA256 sha256 = SHA256.Create();
        return ClientReleaseManifestCodec.ToHexLower(sha256.ComputeHash(stream));
    }

    private static IEnumerable<string> EnumerateBuildFiles(string build)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false };
        foreach (string path in Directory.EnumerateFiles(build, "*", options))
        {
            string relative = Path.GetRelativePath(build, path).Replace('\\', '/');
            if (IsPlayerData(relative))
            {
                continue;
            }

            if (!ClientReleaseManifestCodec.IsSafeRelativePath(relative))
            {
                throw new ReleaseException($"В сборке путь, который нельзя упаковать: {relative}");
            }

            yield return relative;
        }
    }

    private static bool IsPlayerData(string relative)
    {
        string topLevel = relative.Split('/')[0];
        return s_excludedDirectories.Contains(topLevel, StringComparer.OrdinalIgnoreCase)
            || s_excludedFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)
            || s_excludedExtensions.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase);
    }

    private static int ReadClientVersion(string? sourcePath)
    {
        string path = sourcePath ?? FindVersionSource()
            ?? throw new ReleaseException($"Не найден {VersionSourceRelativePath}; укажите --client-version или --version");
        Match match = Regex.Match(File.ReadAllText(path), @"ClientVersion\s*=\s*(\d+)\s*;");
        return match.Success
            ? int.Parse(match.Groups[1].Value)
            : throw new ReleaseException($"В {path} нет константы ClientVersion");
    }

    private static string? FindVersionSource()
    {
        for (DirectoryInfo? directory = new(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, VersionSourceRelativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static RSAParameters ReadKey(string path, bool privateRequired)
    {
        string json = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ReleaseException($"Ключ не читается: {path}");
        }

        RSAParameters key = JsonConvert.DeserializeObject<RSAParameters>(json);
        bool complete = key.Modulus is not null && key.Exponent is not null;
        if (!complete || (privateRequired && key.D is null))
        {
            throw new ReleaseException(privateRequired ? $"{path} - не закрытый ключ" : $"{path} - неполный ключ");
        }

        return key;
    }

    private static string ResolveOutput(string? output, int version, string platform)
    {
        string name = $"kern-client-{version}-{platform}.zip";
        if (string.IsNullOrWhiteSpace(output))
        {
            return name;
        }

        return output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? output : Path.Combine(output, name);
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes)
    {
        using Stream target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        target.Write(bytes, 0, bytes.Length);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using Stream source = entry.Open();
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
            {
                throw new ReleaseException($"Не понял аргумент «{args[i]}»");
            }

            options[args[i][2..]] = args[++i];
        }

        return options;
    }

    private static string Require(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ReleaseException($"Нужен аргумент --{name}");

    private static int ParseVersion(string text, string name) =>
        int.TryParse(text, out int version) && version is >= 1 and <= ushort.MaxValue
            ? version
            : throw new ReleaseException($"--{name}: ожидается число 1..65535, получено «{text}»");
}
