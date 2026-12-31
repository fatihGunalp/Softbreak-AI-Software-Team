namespace EP02.Core.Contracts;

/// <summary>
/// Ajanın ürettiği sonucu temsil eder.
/// </summary>
/// <param name="Text">Cevap metni.</param>
/// <param name="Usage">Bildirilen token kullanımı; bildirilmediyse null.</param>
/// <param name="FinishReason">Bildirilen bitiş nedeni; bildirilmediyse null.</param>
public sealed record AgentResult(
    string Text,
    TokenUsage? Usage,
    string? FinishReason)
{
    /// <summary>Bildirilen maliyet (USD); bildirilmediyse null.</summary>
    public decimal? CostUsd { get; init; }

    /// <summary>Cevabı veren sağlayıcı; bildirilmediyse null.</summary>
    public string? Provider { get; init; }

    /// <summary>Cevabı veren model; bildirilmediyse null.</summary>
    public string? Model { get; init; }

    /// <summary>İstek ile cevap arasında geçen süre; ölçülmediyse null.</summary>
    public TimeSpan? Duration { get; init; }
}
