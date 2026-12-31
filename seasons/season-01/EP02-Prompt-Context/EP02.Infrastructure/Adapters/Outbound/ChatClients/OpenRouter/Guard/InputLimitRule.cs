namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Tek istekteki girdi boyutunu sınırlar.
/// </summary>
internal sealed class InputLimitRule : IExecutionRule
{
    /// <summary>Kuralı denetler.</summary>
    public string? Check(ReservationContext context) =>
        context.InputTokens > context.Policy.MaxInputTokens ? "Girdi sınırı aşılıyor." : null;
}
