using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using System.Globalization;
using EP02.Core.Contracts;

namespace EP02.Cli.Terminal;

/// <summary>
/// Ölçümleri ekrana yazılacak metne çevirir. Ölçülmeyen değer N/A'dır, sıfır değildir.
/// </summary>
public static class Measurements
{
    private const string NoGuarantee =
        "Not: Kalan bütçe uygulamanın sınırıdır; sağlayıcı harcaması için garanti değildir.";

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

    /// <summary>Canlı cevabın altındaki satırlar: istek ölçümü ve oturum bütçesi.</summary>
    public static string Live(AgentResult result, SessionBudget budget)
    {
        string reasoning = result.Usage?.ReasoningTokens is { } tokens
            ? $" (muhakeme {Count(tokens)})"
            : string.Empty;

        return $"Girdi: {Count(result.Usage?.InputTokens)} · "
            + $"Çıktı: {Count(result.Usage?.OutputTokens)}{reasoning} · Süre: {Seconds(result.Duration)}\n"
            + $"Maliyet: {Cost(result.CostUsd)} · " + Budget(budget);
    }

    /// <summary>Çağrı ve bütçe satırları; değerler yalnız korumanın sayaçlarından gelir.</summary>
    public static string Budget(SessionBudget budget) =>
        $"Çağrı: {Calls(budget)}\n"
        + $"Oturum bütçesi: {Spent(budget)}\n"
        + $"Kalan bütçe: {Remaining(budget)}";

    /// <summary>Oturum bütçesi, anahtar limiti ve hesap bakiyesini ayrı bölümlerde, hizalı gösterir.</summary>
    public static string Report(SessionBudget budget, AccountInfo? account)
    {
        string[] key = account?.Key is { } info
            ?
            [
                $"  Limit     : {(info.Unlimited ? "sınırsız" : Money(info.Limit))}",
                $"  Kalan     : {(info.Unlimited ? "sınırsız" : Money(info.Remaining))}",
                $"  Kullanım  : {Money(info.Usage)}",
            ]
            : [$"  Limit     : {Missing(account?.KeyProblem)}"];
        string[] balance = account?.Credit is { } credit
            ?
            [
                $"  Bakiye    : {Money(credit.Balance)}",
                $"  Alınan    : {Money(credit.Total)} · kullanılan {Money(credit.Used)}",
            ]
            : [$"  Bakiye    : {Missing(account?.CreditProblem)}"];

        return string.Join('\n', [
            string.Empty,
            "Oturum bütçesi (uygulama sınırı)",
            $"  Çağrı     : {Calls(budget)}",
            $"  Harcanan  : {Spent(budget)}",
            $"  Kalan     : {Remaining(budget)}",
            string.Empty,
            "API anahtarı limiti (OpenRouter)",
            .. key,
            string.Empty,
            "Hesap bakiyesi (OpenRouter)",
            .. balance,
            string.Empty,
            NoGuarantee,
        ]);
    }

    /// <summary>Hesap tutarları: en az iki, en çok dört ondalık; bilinmiyorsa N/A.</summary>
    private static string Money(decimal? value) =>
        value is { } amount ? amount.ToString("0.00##", Turkish) + " $" : "N/A";

    /// <summary>Yapılan çağrı ve sınır.</summary>
    private static string Calls(SessionBudget budget) =>
        $"{budget.Calls}/{budget.MaxCalls?.ToString(Turkish) ?? "N/A"}";

    /// <summary>Harcanan / bütçe; maliyeti bilinmeyen istek varsa harcanan alt sınırdır.</summary>
    private static string Spent(SessionBudget budget)
    {
        string prefix = budget.IsBlocked ? "en az " : string.Empty;
        string percent = budget.BudgetUsd is { } limit and > 0
            ? $" ({prefix}%{(budget.SpentUsd / limit * 100).ToString("0.00", Turkish)})"
            : string.Empty;

        return $"{prefix}{budget.SpentUsd.ToString("0.000000", Turkish)} / {Cost(budget.BudgetUsd)}{percent}";
    }

    /// <summary>Kalan bütçe eksiye düşmez; bilinmeyen maliyette hesaplanmaz.</summary>
    private static string Remaining(SessionBudget budget)
    {
        if (budget.IsBlocked)
        {
            return "N/A · yeni istek bloke";
        }

        if (budget.BudgetUsd is not { } limit)
        {
            return "N/A";
        }

        return limit >= budget.SpentUsd ? Cost(limit - budget.SpentUsd) : $"{Cost(0m)} · bütçe aşıldı";
    }

    /// <summary>Okunamayan bilgi sıfır değil N/A'dır.</summary>
    private static string Missing(string? problem) => problem is null ? "N/A" : $"N/A ({problem})";
}

/// <summary>Koruma sayaçlarının ve onaylı sınırların o anki görüntüsü.</summary>
public sealed record SessionBudget(int Calls, int? MaxCalls, decimal SpentUsd, decimal? BudgetUsd, bool IsBlocked);
