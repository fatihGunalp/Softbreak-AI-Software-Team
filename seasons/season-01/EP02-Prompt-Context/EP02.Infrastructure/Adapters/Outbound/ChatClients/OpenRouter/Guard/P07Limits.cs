namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>Bir P07 kararının izin verdiği hedef ve en yüksek çalışma değerleri.</summary>
public sealed record P07Limits(
    string Model,
    string Endpoint,
    string Precision,
    decimal BudgetUsd,
    int MaxCalls,
    int MaxInputTokens,
    int MaxOutputTokens,
    TimeSpan Timeout);
