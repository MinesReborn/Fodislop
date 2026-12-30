#nullable enable

namespace Kern.Update;

/// <summary>
/// Состояние установки после переключения на новую версию: «current» уже
/// указывает на <see cref="Unconfirmed"/>, и та должна доказать, что
/// запускается, — иначе установка возвращается к «previous». Ведёт лаунчер;
/// клиент только снимает <see cref="Running"/> при обычном выходе.
/// </summary>
public sealed class UpdateState
{
    public const string FileName = "state";

    /// <summary>Версия, которая ещё не доказала, что запускается; 0 — такой нет.</summary>
    public int Unconfirmed { get; set; }

    /// <summary>Сколько запусков подряд новая версия не дожила до обычного выхода.</summary>
    public int Attempts { get; set; }

    /// <summary>
    /// Лаунчер поднял флаг при старте; клиент снимает его при обычном выходе.
    /// Поднятый при следующем старте — прошлый запуск оборвался сбоем.
    /// </summary>
    public bool Running { get; set; }
}
