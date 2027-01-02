#nullable enable

using System.Globalization;
using Kern.Core.Localization;
using MinesServer.Data;

namespace Kern.Update;

/// <summary>Тексты обновления для игрока: ключи словаря локализации и их аргументы.</summary>
public static class ClientUpdateText
{
    private const double BytesPerMegabyte = 1024d * 1024d;

    public static string Title(ILocalizationService localization) => localization.Get("client.update.title");

    public static string Mandatory(ILocalizationService localization, int version) =>
        localization.Get("client.update.mandatory", version);

    /// <summary>Сборка запущена не из раскладки установки и обновить себя не может.</summary>
    public static string Manual(ILocalizationService localization, int version) =>
        localization.Get("client.update.manual", version);

    public static string Checking(ILocalizationService localization) => localization.Get("client.update.checking");

    public static string Downloading(ILocalizationService localization, int percent) =>
        localization.Get("client.update.downloading", percent);

    /// <summary>Окно необязательного обновления: какой релиз качается.</summary>
    public static string DownloadingVersion(ILocalizationService localization, int version) =>
        localization.Get("client.update.downloading_version", version);

    public static string Installing(ILocalizationService localization) => localization.Get("client.update.installing");

    public static string Restarting(ILocalizationService localization) => localization.Get("client.update.restarting");

    public static string Ready(ILocalizationService localization, int version) =>
        localization.Get("client.update.ready", version);

    public static string Failed(ILocalizationService localization, int version, ClientUpdateFailure failure) =>
        localization.Get("client.update.failed", version, Reason(localization, failure));

    public static string Reason(ILocalizationService localization, ClientUpdateFailure failure) =>
        localization.Get("client.update.failure." + failure switch
        {
            ClientUpdateFailure.ManifestUnavailable => "manifest_unavailable",
            ClientUpdateFailure.ManifestRejected => "manifest_rejected",
            ClientUpdateFailure.FileCorrupted => "file_corrupted",
            ClientUpdateFailure.NotWritable => "not_writable",
            ClientUpdateFailure.ApplyFailed => "apply_failed",
            ClientUpdateFailure.RelaunchFailed => "relaunch_failed",
            _ => "apply_failed",
        });

    public static string RestartNow(ILocalizationService localization) => localization.Get("client.update.restart_now");

    public static string Later(ILocalizationService localization) => localization.Get("client.update.later");

    public static string Retry(ILocalizationService localization) => localization.Get("client.update.retry");

    public static string Cancel(ILocalizationService localization) => localization.Get("client.update.cancel");

    public static string Close(ILocalizationService localization) => localization.Get("client.update.close");

    public static string Exit(ILocalizationService localization) => localization.Get("client.update.exit");

    /// <summary>Строка под шкалой: «214 МБ / 456 МБ · 38 МБ/с»; скорость ещё не измерена — без неё.</summary>
    public static string Transfer(ILocalizationService localization, long receivedBytes, long totalBytes, double bytesPerSecond)
    {
        string text = Size(localization, receivedBytes) + " / " + Size(localization, totalBytes);
        return bytesPerSecond <= 0d ? text : text + " · " + Speed(localization, bytesPerSecond);
    }

    public static string Size(ILocalizationService localization, long bytes) =>
        localization.Get("client.update.size_fmt", Megabytes(bytes, "0.#"));

    public static string Speed(ILocalizationService localization, double bytesPerSecond) =>
        localization.Get("client.update.speed_fmt", Megabytes(bytesPerSecond, bytesPerSecond < BytesPerMegabyte ? "0.00" : "0.#"));

    private static string Megabytes(double bytes, string format) =>
        (bytes / BytesPerMegabyte).ToString(format, CultureInfo.InvariantCulture);
}
