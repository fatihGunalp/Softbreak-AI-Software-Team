using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Her isteği reddeden sahte kural.
/// </summary>
internal sealed class RejectingRule : IExecutionRule
{
    /// <summary>Sabit ret nedeni döndürür.</summary>
    public string? Check(ReservationContext context) => "ek kural";
}
