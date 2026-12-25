/// <summary>
/// Sezonun ortak çalışma politikası (şema sürümü 1). Yalnız sınırları taşır: API anahtarı, oturum onayı,
/// sayaçlar ve ölçümler kaydedilmez. Kayıtlı politika tek başına ücretli çağrı yetkisi vermez.
/// </summary>
internal sealed record ExecutionPolicy
{
    public const int CurrentSchemaVersion = 1;

    public static IReadOnlyList<decimal> BudgetOptions { get; } = [0.01m, 0.10m, 0.50m, 1.00m];
    public static IReadOnlyList<int> CallOptions { get; } = [3, 10, 20, 100];
    public static IReadOnlyList<int> TimeoutOptions { get; } = [60, 120, 300];

    public required int SchemaVersion { get; init; }
    public required decimal BudgetUsd { get; init; }
    public required int MaxCalls { get; init; }
    public required int TimeoutSeconds { get; init; }

    /// <summary>Her zaman 0.</summary>
    public required int RetryCount { get; init; }

    /// <summary>Her zaman true.</summary>
    public required bool RequireHumanApproval { get; init; }

    public static ExecutionPolicy Create(decimal budgetUsd, int maxCalls, int timeoutSeconds) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        BudgetUsd = budgetUsd,
        MaxCalls = maxCalls,
        TimeoutSeconds = timeoutSeconds,
        RetryCount = 0,
        RequireHumanApproval = true,
    };

    /// <returns>İlk sorun; geçerliyse null. Yalnız sunulan seçenekler kabul edilir.</returns>
    public string? Validate() =>
        SchemaVersion != CurrentSchemaVersion ? "Desteklenmeyen schemaVersion."
        : !BudgetOptions.Contains(BudgetUsd) ? "budgetUsd sunulan seçeneklerden biri değil."
        : !CallOptions.Contains(MaxCalls) ? "maxCalls sunulan seçeneklerden biri değil."
        : !TimeoutOptions.Contains(TimeoutSeconds) ? "timeoutSeconds sunulan seçeneklerden biri değil."
        : RetryCount != 0 ? "retryCount 0 olmalı."
        : !RequireHumanApproval ? "requireHumanApproval true olmalı."
        : null;
}
