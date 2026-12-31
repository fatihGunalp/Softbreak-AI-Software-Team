namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Girdi ve çıktının model kapasitesine sığmasını ister.
/// </summary>
internal sealed class ContextCapacityRule : IExecutionRule
{
    /// <summary>Kuralı denetler.</summary>
    public string? Check(ReservationContext context) =>
        context.Policy.ContextLength is not { } length
            || (long)context.InputTokens + context.Settings.MaxOutputTokens > length
                ? "Bağlam kapasitesi bilinmiyor veya yetersiz."
                : null;
}
