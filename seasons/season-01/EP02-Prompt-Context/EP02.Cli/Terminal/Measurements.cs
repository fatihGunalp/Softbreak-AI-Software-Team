using System.Globalization;
using EP02.Core.Contracts;

namespace EP02.Cli.Terminal;

/// <summary>
/// Ölçümleri ekrana yazılacak metne çevirir. Ölçülmeyen değer N/A'dır, sıfır değildir.
/// </summary>
public static class Measurements
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Tek cevabın ölçüm satırını üretir. Muhakeme token'ı toplama eklenmez.</summary>
    public static string Line(AgentResult result)
    {
        string reasoning = result.Usage?.ReasoningTokens is { } tokens
            ? $" (muhakeme {Count(tokens)})"
            : string.Empty;

        return $"Girdi: {Count(result.Usage?.InputTokens)} · "
            + $"Çıktı: {Count(result.Usage?.OutputTokens)}{reasoning} · "
            + $"Maliyet: {Cost(result.CostUsd)} · Süre: {Seconds(result.Duration)}";
    }

    /// <summary>Token sayısını yazar.</summary>
    public static string Count(long? value) => value?.ToString("N0", Turkish) ?? "N/A";

    /// <summary>Maliyeti dolar olarak yazar.</summary>
    public static string Cost(decimal? value) =>
        value is { } cost ? cost.ToString("0.000000", Turkish) + " $" : "N/A";

    /// <summary>Süreyi saniye olarak yazar.</summary>
    public static string Seconds(TimeSpan? value) =>
        value is { } time ? time.TotalSeconds.ToString("0.00", Turkish) + " sn" : "N/A";
}
