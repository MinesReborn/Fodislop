#nullable enable

namespace Kern.Update;

public enum ReleaseStepKind : byte
{
    Replace,
    Add,
    Remove,
}

/// <summary>
/// Один файл папки игры в применении релиза: заменить на скачанный, добавить
/// новый или убрать лишний. Состояние шага не хранится — оно вычисляется по
/// диску (что стоит на месте, что лежит в резерве, что осталось скачанным),
/// поэтому журнал пишется один раз, до первого переименования.
/// </summary>
public sealed class ReleaseStep
{
    public string Path { get; set; } = string.Empty;

    public ReleaseStepKind Kind { get; set; }

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}
