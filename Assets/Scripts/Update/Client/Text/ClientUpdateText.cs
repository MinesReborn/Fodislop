#nullable enable

using Kern.Core.Localization;
using MinesServer.Data;

namespace Kern.Update;

/// <summary>Тексты обновления для игрока: ключи словаря локализации и их аргументы.</summary>
public static class ClientUpdateText
{
    public static string Title(ILocalizationService localization) => localization.Get("client.update.title");

    public static string Mandatory(ILocalizationService localization, int version) =>
        localization.Get("client.update.mandatory", version);

    /// <summary>Сборка запущена не из раскладки установки и обновить себя не может.</summary>
    public static string Manual(ILocalizationService localization, int version) =>
        localization.Get("client.update.manual", version);

    public static string Checking(ILocalizationService localization) => localization.Get("client.update.checking");

    public static string Downloading(ILocalizationService localization, int percent) =>
        localization.Get("client.update.downloading", percent);

    public static string Installing(ILocalizationService localization) => localization.Get("client.update.installing");

    public static string Restarting(ILocalizationService localization) => localization.Get("client.update.restarting");

    public static string Ready(ILocalizationService localization, int version) =>
        localization.Get("client.update.ready", version, RestartNow(localization));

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

    public static string Exit(ILocalizationService localization) => localization.Get("client.update.exit");
}
