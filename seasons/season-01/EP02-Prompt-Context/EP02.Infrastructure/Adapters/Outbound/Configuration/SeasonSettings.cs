using System.Globalization;
using System.Text;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

namespace EP02.Infrastructure.Adapters.Outbound.Configuration;

/// <summary>
/// EP01'de kaydedilen model seçimi (model-config.json, şema 3). Yalnız okunur.
/// </summary>
public sealed record SeasonModel(
    int SchemaVersion,
    string ModelId,
    string ModelName,
    string Provider,
    string ProviderSlug,
    string Endpoint,
    string? Precision,
    bool AllowFallbacks,
    bool RequireParameters,
    int? MaxOutputTokens,
    string? ReasoningMode,
    SeasonPricing? Pricing,
    DateTimeOffset ApprovedAtUtc)
{
    private const int MaxTextLength = 200;
    private const int MaxOutputTokensCeiling = 1_000_000;
    private const decimal MaxPricePerMillion = 1_000_000_000m;

    /// <summary>EP01 ile eşdeğer yapısal denetim; geçersiz ilk alanın adını, sorun yoksa null döndürür.</summary>
    public string? Validate()
    {
        if (SchemaVersion != 3)
        {
            return "schemaVersion";
        }

        if (!IsText(ModelId) || ModelId.Any(char.IsWhiteSpace)
            || ModelId.Split('/') is not [{ Length: > 0 }, { Length: > 0 }])
        {
            return "modelId";
        }

        foreach ((string field, string value) in new[]
        {
            ("modelName", ModelName), ("provider", Provider),
            ("providerSlug", ProviderSlug), ("endpoint", Endpoint),
        })
        {
            if (!IsText(value))
            {
                return field;
            }
        }

        if (Endpoint.Any(char.IsWhiteSpace) || Endpoint.Split('/')[0] != ProviderSlug)
        {
            return "endpoint";
        }

        if (Precision is not null && !OpenRouterOptions.IsKnownQuantization(Precision))
        {
            return "precision";
        }

        if (AllowFallbacks)
        {
            return "allowFallbacks";
        }

        if (!RequireParameters)
        {
            return "requireParameters";
        }

        if (MaxOutputTokens is not (> 0 and <= MaxOutputTokensCeiling))
        {
            return "maxOutputTokens";
        }

        if (ReasoningMode is not ("providerDefault" or "disabled"))
        {
            return "reasoningMode";
        }

        if (Pricing is null)
        {
            return "pricing";
        }

        if (Pricing.Currency != "USD")
        {
            return "pricing.currency";
        }

        if (Pricing.Unit != "perMillionTokens")
        {
            return "pricing.unit";
        }

        if (Pricing.Input is not (>= 0 and <= MaxPricePerMillion))
        {
            return "pricing.input";
        }

        if (Pricing.Output is not (>= 0 and <= MaxPricePerMillion))
        {
            return "pricing.output";
        }

        if (!IsUtcTime(Pricing.CatalogRetrievedAtUtc))
        {
            return "pricing.catalogRetrievedAtUtc";
        }

        return IsUtcTime(ApprovedAtUtc) ? null : "approvedAtUtc";
    }

    /// <summary>Boş olmayan, sınırlı uzunlukta, görünmez veya kontrol karakteri içermeyen metin.</summary>
    private static bool IsText(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxTextLength
        && value.EnumerateRunes().All(rune => Rune.GetUnicodeCategory(rune) is not (
            UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator));

    /// <summary>Sıfır ofsetli ve 2000 yılından sonraki zaman.</summary>
    private static bool IsUtcTime(DateTimeOffset time) => time.Offset == TimeSpan.Zero && time.Year >= 2000;
}

/// <summary>
/// Kaydedilen fiyat; değerler 1 milyon token başına USD'dir.
/// </summary>
public sealed record SeasonPricing(
    string Currency,
    string Unit,
    decimal? Input,
    decimal? Output,
    DateTimeOffset CatalogRetrievedAtUtc,
    bool IsConditional);

/// <summary>
/// Çalışma sınırları (execution-policy.json, şema 1 veya 2). Tek başına çağrı izni değildir.
/// </summary>
public sealed record SeasonPolicy(
    int SchemaVersion,
    decimal BudgetUsd,
    int MaxCalls,
    int TimeoutSeconds,
    int RetryCount,
    bool RequireHumanApproval,
    int? MaxInputTokens = null)
{
    /// <summary>Onaylı oturum bütçeleri (USD).</summary>
    public static readonly IReadOnlyList<decimal> Budgets = [0.01m, 0.10m, 0.50m, 1.00m];
    /// <summary>Onaylı çağrı sınırları.</summary>
    public static readonly IReadOnlyList<int> Calls = [3, 10, 20, 100];
    /// <summary>Onaylı bekleme süreleri (saniye).</summary>
    public static readonly IReadOnlyList<int> Timeouts = [60, 120, 300];
    /// <summary>Onaylı tahmini girdi sınırları.</summary>
    public static readonly IReadOnlyList<int> InputLimits = [4000, 8000, 16000, 32000];

    /// <summary>Şema 1'de ve aktarımda kullanılan tahmini girdi sınırı.</summary>
    public const int DefaultMaxInputTokens = 4000;

    /// <summary>Kaydedilecek biçim: şema 2; girdi sınırı yoksa varsayılan.</summary>
    public SeasonPolicy ToCurrent() =>
        this with { SchemaVersion = 2, MaxInputTokens = MaxInputTokens ?? DefaultMaxInputTokens };

    /// <summary>Onaylı seçenek denetimi; geçersiz ilk alanın adını, sorun yoksa null döndürür.</summary>
    public string? Validate() =>
        SchemaVersion is not (1 or 2) ? "schemaVersion"
        : !Budgets.Contains(BudgetUsd) ? "budgetUsd"
        : !Calls.Contains(MaxCalls) ? "maxCalls"
        : !Timeouts.Contains(TimeoutSeconds) ? "timeoutSeconds"
        : RetryCount != 0 ? "retryCount"
        : !RequireHumanApproval ? "requireHumanApproval"
        : SchemaVersion == 1 && MaxInputTokens is not null ? "maxInputTokens"
        : SchemaVersion == 2 && !(MaxInputTokens is { } limit && InputLimits.Contains(limit)) ? "maxInputTokens"
        : null;
}

/// <summary>
/// Birlikte okunan iki ayar.
/// </summary>
public sealed record SeasonSettings(SeasonModel Model, SeasonPolicy Policy);
