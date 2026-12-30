#nullable enable

namespace Kern.Update;

/// <summary>
/// Открытый ключ, которым подписан каждый релиз клиента (в config.json сервера — тот же).
/// Меняется только вместе с клиентом, которому он вшит: прежний клиент не примет релиз,
/// подписанный новым ключом, и обновится только вручную. Генерирует `kern-release keygen`.
/// </summary>
public static class ReleaseSigningKey
{
    public const string PublicKeyJson = """
        {
          "Modulus": "wJ+wkCiaB+dVnHmGwj41JZN3FKr/yCO5qgMAx+H0GENdlSMjfotwYsRzQ+AgBPPCP+lWsexrdxVy04BNAuse1Mmg+HHLkm/q7p0grKWqNgvdjyZXWrP+CZaZUhhFUC2JIMl7c5JIphU3uNDClH6O1D0qeLFfAvD7nLZMsC4GKIav1Ibszh6v325cR7TkMMROz8d7YjeolSwxP+iBlAV7X+8A766BPXnyh22TCRtTNJ9R1I8Rxw2th9vKXi+lMJG2tcFhXf7JCo8y1vi6LSO2DquSuLNdr0QmBJ2b/VhXYa6NMl3vMKibkKlyY742iOVlsF5AAqpfGV/B1E2kchhYfz0eFQxubsHMPS4EYp9zGx9GZlQwgwNl/OCXMlem39eMwQ8oOzFCFXxe4eApSqysnTZm4JbOO3HCn06Fpmg2NMFGkV2kVsVt8U3qqbj0QYk19eCcIQ3lzRrq7/It5fSPWdYjPVGeG7Yzk/1Ykfli5aTuzqJ5VnbvbcoZSdNbvj5F",
          "Exponent": "AQAB"
        }
        """;
}
