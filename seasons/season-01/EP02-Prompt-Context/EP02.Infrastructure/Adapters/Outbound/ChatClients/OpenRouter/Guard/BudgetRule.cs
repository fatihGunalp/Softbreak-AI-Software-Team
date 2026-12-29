namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// En kötü durumda bile bütçenin aşılmamasını ister.
/// </summary>
internal sealed class BudgetRule : IExecutionRule
{
    /// <summary>Kuralı denetler.</summary>
    public string? Check(ReservationContext context)
    {
        if (context.Policy.PromptPrice is not { } prompt
            || context.Policy.CompletionPrice is not { } completion)
        {
            return "Fiyat bilinmiyor.";
        }

        decimal worst = context.InputTokens * prompt + context.Settings.MaxOutputTokens * completion;

        return context.SpentUsd + worst > context.Policy.BudgetUsd ? "Bütçe aşılabilir." : null;
    }
}
