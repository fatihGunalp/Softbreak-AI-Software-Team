namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Bir kuralın karar verirken gördüğü bilgiler.
/// </summary>
/// <param name="Settings">Onaylanan seçim.</param>
/// <param name="Policy">Onaylanan sınırlar.</param>
/// <param name="InputTokens">İsteğin tahmini girdi boyutu.</param>
/// <param name="Calls">Daha önce yapılan istek sayısı.</param>
/// <param name="SpentUsd">Daha önce harcanan tutar.</param>
public sealed record ReservationContext(
    OpenRouterOptions Settings,
    ExecutionPolicy Policy,
    int InputTokens,
    int Calls,
    decimal SpentUsd);
