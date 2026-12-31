namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Oturumdaki istek sayısını sınırlar.
/// </summary>
internal sealed class CallLimitRule : IExecutionRule
{
    /// <summary>Kuralı denetler.</summary>
    public string? Check(ReservationContext context) =>
        context.Calls >= context.Policy.MaxCalls ? "Çağrı sayısı sınırına ulaşıldı." : null;
}
