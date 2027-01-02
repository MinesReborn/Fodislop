#nullable enable

using System;

namespace Kern.Update;

/// <summary>Стадия обновления для интерфейса меню.</summary>
public enum ClientUpdateStatus
{
    /// <summary>Обновления нет: клиент актуален или сервер его не предлагает.</summary>
    UpToDate,
    /// <summary>Сервер предложил релиз; он качается только по кнопке игрока.</summary>
    Available,
    /// <summary>Релиз качается.</summary>
    Downloading,
    /// <summary>Релиз скачан и проверен, ждёт перезапуска.</summary>
    Ready,
    /// <summary>Версия встаёт на место, клиент перезапускается.</summary>
    Applying,
    /// <summary>Закачка или установка сорвались; по кнопке — новая попытка.</summary>
    Failed,
}

/// <summary>
/// Обновление глазами меню: кнопка в строке версии спрашивает состояние и по
/// нажатию открывает окно обновления. Обязательное обновление меню не ведёт —
/// его экран показывает служба сама.
/// </summary>
public interface IClientUpdateController
{
    /// <summary>Состояние или предложение версий изменились.</summary>
    event Action? Changed;

    ClientUpdateStatus Status { get; }

    /// <summary>Версия, на которую предлагается перейти; 0, если обновления нет.</summary>
    int TargetVersion { get; }

    /// <summary>
    /// Нажатие «Обновить»: предложенный релиз начинает качаться, окно показывает
    /// прогресс; скачанный — спрашивает перезапуск. Ожидает главного потока.
    /// </summary>
    void Open();

    /// <summary>Отменяет закачку необязательного релиза и закрывает окно; скачанное остаётся для докачки.</summary>
    void Cancel();
}
