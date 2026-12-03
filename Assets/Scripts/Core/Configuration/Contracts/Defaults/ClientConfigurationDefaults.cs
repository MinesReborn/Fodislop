#nullable enable

namespace Kern.Core;

public static class ClientConfigurationDefaults
{
    // Дефолт: клиент сразу подключается к серверу
    // test.mines3.firetype.ru:9090 (порт из appsettings.Staging.json сервера, ключ Mines3:Port).
    public const string DefaultServerHost = "test.mines3.firetype.ru";
    public const int DefaultServerPort = 9090;
    // HTTP-порт API сервера (эндпоинт /api/status/online для бейджа онлайна
    // в главном меню). Закреплён в appsettings.json сервера (Kestrel:Http).
    public const int DefaultApiPort = 5460;
    public const bool DefaultHDREnabled = false;
}
