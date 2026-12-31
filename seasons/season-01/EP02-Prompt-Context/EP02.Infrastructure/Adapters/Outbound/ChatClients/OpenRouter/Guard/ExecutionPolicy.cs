namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// İnsanın onayladığı çalışma sınırları.
/// </summary>
/// <param name="MaxCalls">Oturumdaki en fazla istek; başarısız denemeler dahildir.</param>
/// <param name="BudgetUsd">Oturumun harcama sınırı.</param>
/// <param name="MaxInputTokens">Tek istekteki en fazla tahmini girdi.</param>
/// <param name="ContextLength">Modelin bağlam kapasitesi; bilinmiyorsa istek reddedilir.</param>
/// <param name="PromptPrice">Girdi token fiyatı; bilinmiyorsa istek reddedilir.</param>
/// <param name="CompletionPrice">Çıktı token fiyatı; bilinmiyorsa istek reddedilir.</param>
/// <param name="Timeout">Cevap için en uzun bekleme.</param>
public sealed record ExecutionPolicy(
    int MaxCalls,
    decimal BudgetUsd,
    int MaxInputTokens,
    int? ContextLength,
    decimal? PromptPrice,
    decimal? CompletionPrice,
    TimeSpan Timeout)
{
    /// <summary>Anlamsız sınırlarla onay verilmesini engeller.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCalls);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BudgetUsd);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxInputTokens);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Timeout, TimeSpan.Zero);

        if (PromptPrice < 0 || CompletionPrice < 0)
        {
            throw new ArgumentException("Fiyat negatif olamaz.");
        }
    }
}
