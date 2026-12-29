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
    string? FinishReason);
